using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// Design D7, Q20: when the order is cancelled under the agent, the agent has no active delivery, finds it in
/// history as Cancelled with its reason code, and any further action returns the terminal-state 409.
/// </summary>
public sealed class CancelledUnderAgentTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public CancelledUnderAgentTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Agent_sees_a_cancelled_delivery_only_in_history_with_its_reason_code()
    {
        var (orderId, agentId) = await PlaceAcceptedOrderAndNewOnlineAgentAsync();
        using var client = CreateAgentClient(agentId);

        // The agent claims the delivery through the API, which also makes them Busy.
        var pending = JsonDocument.Parse(await (await client.GetAsync("/api/agent/deliveries/pending")).Content.ReadAsStringAsync());
        var deliveryId = pending.RootElement.EnumerateArray()
            .Single(item => item.GetProperty("orderId").GetInt32() == orderId)
            .GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/agent/deliveries/active")).StatusCode);

        // The Admin cancel endpoint lives on the Admin host; the same use case runs here directly.
        using (var scope = _factory.Services.CreateScope())
        {
            var adminId = await TestAdmin.AddAsync(_factory.Services);
            var handler = scope.ServiceProvider.GetRequiredService<CancelFulfillmentHandler>();
            var result = await handler.Handle(new CancelFulfillmentCommand(
                orderId, new FulfillmentActor.Admin(adminId), FulfillmentReasonCode.RestaurantRequested, Note: null));
            Assert.True(result.IsSuccess, result.Error?.Code);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/agent/deliveries/active")).StatusCode);

        var history = await client.GetAsync("/api/agent/deliveries/history");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        using (var document = JsonDocument.Parse(await history.Content.ReadAsStringAsync()))
        {
            var entry = document.RootElement.EnumerateArray()
                .Single(item => item.GetProperty("id").GetInt32() == deliveryId);
            Assert.Equal("Cancelled", entry.GetProperty("status").GetString());
            Assert.Equal("RestaurantRequested", entry.GetProperty("reasonCode").GetString());
        }

        var arrive = await client.PostAsync($"/api/agent/deliveries/{deliveryId}/arrived-at-restaurant", null);
        Assert.Equal(HttpStatusCode.Conflict, arrive.StatusCode);
        using var problem = JsonDocument.Parse(await arrive.Content.ReadAsStringAsync());
        Assert.Equal("DeliveryTerminalStateException", problem.RootElement.GetProperty("errorCode").GetString());
    }

    private async Task<(int OrderId, int AgentId)> PlaceAcceptedOrderAndNewOnlineAgentAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();

        var email = $"cancelled-agent-{Guid.NewGuid():N}@test.com";
        var agent = User.Register(email, email, "Cancelled Agent");
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        agent.UpdateLocation(new GeoLocation(30.0444m, 31.2357m));
        Assert.True((await userManager.CreateAsync(agent, "Password1!")).Succeeded);
        await userManager.AddToRoleAsync(agent, "DeliveryAgent");

        var existing = await db.Orders.AsNoTracking().SingleAsync(order => order.Id == _factory.OrderId);
        var restaurant = await db.Restaurants.SingleAsync(item => item.Id == existing.RestaurantId);
        var placedAt = DateTime.UtcNow.AddMinutes(-1);
        var order = Order.CreateFromCheckout(
            existing.CustomerId,
            restaurant.Id,
            restaurantName: restaurant.Name,
            [new CheckoutItemSnapshot(existing.Items.First().ProductId, "Item", new Money(10m), 1)],
            new DeliveryAddressSnapshot("1 Test Street", "Cairo", "1"),
            placedAt);
        await db.Orders.AddAsync(order);
        await db.SaveChangesAsync();

        var fulfillment = new OrderFulfillment(order.Id, order.RestaurantId, placedAt, TimeSpan.FromMinutes(10));
        fulfillment.Accept(order.RestaurantId, placedAt);
        await db.OrderFulfillments.AddAsync(fulfillment);
        await db.Deliveries.AddAsync(new Talabat.Domain.Aggregates.DeliveryManagement.Delivery(
            order.Id,
            order.CustomerId,
            restaurant.Id,
            restaurant.Name,
            new DeliveryAddressSnapshot(
                restaurant.PickupAddress.Street,
                restaurant.PickupAddress.City,
                restaurant.PickupAddress.BuildingNumber,
                restaurant.PickupAddress.Floor),
            new DeliveryAddressSnapshot("1 Test Street", "Cairo", "1"),
            placedAt));
        await db.SaveChangesAsync();

        return (order.Id, agent.Id);
    }

    private HttpClient CreateAgentClient(int agentId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, agentId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "DeliveryAgent");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "delivery.api");
        return client;
    }
}
