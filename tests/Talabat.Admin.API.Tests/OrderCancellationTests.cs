using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>Design §4 tests 23, 24 and 34 (cancel): an Admin cancels an order before hand-over (D7, Q18, Q20).</summary>
public sealed class OrderCancellationTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly object RestaurantRequested = new { reasonCode = "RestaurantRequested" };

    private readonly AdminWebApplicationFactory _factory;

    public OrderCancellationTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = _factory.CreateClient();
    }

    [Fact]
    public async Task Cancel_requires_admin_access()
    {
        var orderId = await PlaceOrderAsync(accept: false);
        using var anonymous = _factory.CreateClient();
        using var nonAdmin = CreateClient(_factory.NonAdminUserId, null, "admin.api");
        using var noScope = CreateClient(_factory.AdminUserId, "Admin", "delivery.api");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Url(orderId), RestaurantRequested)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nonAdmin.PostAsJsonAsync(Url(orderId), RestaurantRequested)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noScope.PostAsJsonAsync(Url(orderId), RestaurantRequested)).StatusCode);
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, (await ReadFulfillmentAsync(orderId)).Status);
    }

    // Design §4 test 23 at the API: actor Admin, delivery cancelled, agent Available.
    [Fact]
    public async Task Admin_cancel_after_assignment_cancels_delivery_and_frees_agent()
    {
        var orderId = await PlaceOrderAsync(accept: true);
        var agentId = await ClaimByNewAgentAsync(orderId);
        using var admin = CreateClient(_factory.AdminUserId, "Admin", "admin.api");

        var response = await admin.PostAsJsonAsync(Url(orderId), new { reasonCode = "RestaurantRequested", note = "Owner called" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("orderId").GetInt32());
        Assert.Equal("Cancelled", body.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal("Admin", body.GetProperty("cancelledBy").GetString());
        Assert.Equal("RestaurantRequested", body.GetProperty("reasonCode").GetString());

        var fulfillment = await ReadFulfillmentAsync(orderId);
        Assert.Equal(OrderFulfillmentStatus.Cancelled, fulfillment.Status);
        Assert.Equal(CancellationActor.Admin, fulfillment.CancelledBy);
        Assert.Equal("Owner called", fulfillment.ReasonNote);
        var delivery = await ReadDeliveryAsync(orderId);
        Assert.Equal(DeliveryStatus.Cancelled, delivery!.Status);
        Assert.Equal(agentId, delivery.AssignedAgentId);
        Assert.Equal(DeliveryAgentStatus.Available, await ReadAgentStatusAsync(agentId));
    }

    // D7: before acceptance there is no delivery; the Admin may still cancel.
    [Fact]
    public async Task Admin_cancels_a_placed_order()
    {
        var orderId = await PlaceOrderAsync(accept: false);
        using var admin = CreateClient(_factory.AdminUserId, "Admin", "admin.api");

        var response = await admin.PostAsJsonAsync(Url(orderId), new { reasonCode = "SuspectedFraud" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(OrderFulfillmentStatus.Cancelled, (await ReadFulfillmentAsync(orderId)).Status);
        Assert.Null(await ReadDeliveryAsync(orderId));
    }

    // Design §4 test 24 at the API.
    [Fact]
    public async Task Cancel_after_handover_returns_409()
    {
        var orderId = await PlaceOrderAsync(accept: true);
        var agentId = await ClaimByNewAgentAsync(orderId, handOver: true);
        using var admin = CreateClient(_factory.AdminUserId, "Admin", "admin.api");

        var response = await admin.PostAsJsonAsync(Url(orderId), RestaurantRequested);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("OrderNoLongerCancellable", problem.GetProperty("errorCode").GetString());
        Assert.Equal(OrderFulfillmentStatus.HandedOver, (await ReadFulfillmentAsync(orderId)).Status);
        Assert.Equal(DeliveryStatus.PickedUp, (await ReadDeliveryAsync(orderId))!.Status);
        Assert.Equal(DeliveryAgentStatus.Busy, await ReadAgentStatusAsync(agentId));
    }

    // D13: the Admin list only; a missing code or another action's code is 400.
    [Fact]
    public async Task Cancel_with_a_missing_or_wrong_reason_returns_400()
    {
        var orderId = await PlaceOrderAsync(accept: true);
        using var admin = CreateClient(_factory.AdminUserId, "Admin", "admin.api");

        var wrongCode = await admin.PostAsJsonAsync(Url(orderId), new { reasonCode = "KitchenIssue" });
        var missingCode = await admin.PostAsJsonAsync(Url(orderId), new { note = "No code" });

        Assert.Equal(HttpStatusCode.BadRequest, wrongCode.StatusCode);
        Assert.Equal(
            "ReasonCodeNotAllowedException",
            (await wrongCode.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, missingCode.StatusCode);
        Assert.Equal(
            "ReasonCodeRequiredException",
            (await missingCode.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
        Assert.Equal(OrderFulfillmentStatus.Accepted, (await ReadFulfillmentAsync(orderId)).Status);
    }

    [Fact]
    public async Task Cancel_unknown_order_returns_not_found()
    {
        using var admin = CreateClient(_factory.AdminUserId, "Admin", "admin.api");

        var response = await admin.PostAsJsonAsync(Url(int.MaxValue), RestaurantRequested);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("OrderNotFound", problem.GetProperty("errorCode").GetString());
    }

    private static string Url(int orderId) => $"/api/orders/{orderId}/cancel";

    private async Task<int> PlaceOrderAsync(bool accept)
    {
        int orderId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            var placedAt = DateTime.UtcNow.AddMinutes(-1);
            var order = Order.CreateFromCheckout(
                _factory.NonAdminUserId,
                restaurantId: 1,
                restaurantName: "Cairo Grill",
                [new CheckoutItemSnapshot(101, "Seeded item", new Money(50m), 1)],
                new DeliveryAddressSnapshot("Street", "Cairo", "10"),
                placedAt);
            await db.Orders.AddAsync(order);
            await db.SaveChangesAsync();

            await db.OrderFulfillments.AddAsync(
                new OrderFulfillment(order.Id, order.RestaurantId, placedAt, TimeSpan.FromMinutes(10)));
            await db.SaveChangesAsync();
            orderId = order.Id;
        }

        if (accept)
        {
            using var admin = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/orders/{orderId}/accept", null)).StatusCode);
        }

        return orderId;
    }

    /// <summary>An online agent claims the order's delivery and, optionally, has the food handed over.</summary>
    private async Task<int> ClaimByNewAgentAsync(int orderId, bool handOver = false)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();

        var email = $"cancel-agent-{Guid.NewGuid():N}@test.com";
        var agent = User.Register(email, email, "Cancel Agent");
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        Assert.True((await users.CreateAsync(agent, "Password1!")).Succeeded);

        var now = DateTime.UtcNow;
        var delivery = await db.Deliveries.SingleAsync(item => item.OrderId == orderId);
        new DeliveryAssignmentDomainService().Assign(delivery, agent, now);

        if (handOver)
        {
            var fulfillment = await db.OrderFulfillments.SingleAsync(item => item.OrderId == orderId);
            fulfillment.MarkReady(fulfillment.RestaurantId, now.AddSeconds(1));
            delivery.MarkArrivedAtRestaurant(agent.Id, now.AddSeconds(1));
            delivery.MarkPickedUp(agent.Id, now.AddSeconds(2));
            fulfillment.HandOver(fulfillment.RestaurantId, now.AddSeconds(2));
        }

        await db.SaveChangesAsync();
        return agent.Id;
    }

    private async Task<OrderFulfillment> ReadFulfillmentAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.OrderFulfillments.AsNoTracking().SingleAsync(item => item.OrderId == orderId);
    }

    private async Task<Delivery?> ReadDeliveryAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(item => item.OrderId == orderId);
    }

    private async Task<DeliveryAgentStatus?> ReadAgentStatusAsync(int agentId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == agentId)
            .Select(user => user.DeliveryAgentStatus)
            .SingleAsync();
    }

    private HttpClient CreateClient(int subject, string? role, string scope)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, scope);
        if (role is not null) client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, role);
        return client;
    }
}
