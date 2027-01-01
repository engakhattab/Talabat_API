using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.DeliveryAgents.EndDeliveryForAgent;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// P8-T5b, spec 014 "Acting for others": what the agent finds in their app after an Admin ended their delivery for
/// them.
/// </summary>
public sealed class EndedForAgentTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public EndedForAgentTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Theory]
    [InlineData("Failed")]
    [InlineData("Delivered")]
    public async Task A_delivery_an_admin_ended_is_history_and_the_agent_can_work_again(string ending)
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        using var agent = _factory.CreateAgentClient(agentId);
        await AssertStatusAsync(HttpStatusCode.NoContent, agent.PutAsync("/api/agent/status/online", null));
        var deliveryId = await PickUpNewDeliveryAsync(agent);

        await EndFromTheAdminAsync(deliveryId, ending);

        await AssertStatusAsync(HttpStatusCode.NotFound, agent.GetAsync("/api/agent/deliveries/active"));
        using var status = await ReadAsync(agent, "/api/agent/status");
        Assert.Equal("Available", status.RootElement.GetProperty("status").GetString());
        using var history = await ReadAsync(agent, "/api/agent/deliveries/history");
        var entry = history.RootElement.EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == deliveryId);
        Assert.Equal(ending, entry.GetProperty("status").GetString());
        Assert.Equal(
            ending == "Failed" ? "CustomerUnreachable" : null, entry.GetProperty("reasonCode").GetString());

        // The app may not have refreshed, so the agent still presses its buttons.
        await AssertOverAsync(agent.PostAsync($"/api/agent/deliveries/{deliveryId}/out-for-delivery", null));
        await AssertOverAsync(agent.PostAsync($"/api/agent/deliveries/{deliveryId}/delivered", null));
        await AssertOverAsync(agent.PostAsync(
            $"/api/agent/deliveries/{deliveryId}/fail",
            new StringContent("""{"reasonCode":"CustomerRefused"}""", System.Text.Encoding.UTF8, "application/json")));

        var next = await _factory.CreatePendingDeliveryAsync();
        await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync($"/api/agent/deliveries/{next}/assign", null));
    }

    // Claimed over the API; the food is made ready by the restaurant's side, which has no route on this host.
    private async Task<int> PickUpNewDeliveryAsync(HttpClient agent)
    {
        var deliveryId = await _factory.CreatePendingDeliveryAsync();
        await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null));
        await AssertStatusAsync(
            HttpStatusCode.OK, agent.PostAsync($"/api/agent/deliveries/{deliveryId}/arrived-at-restaurant", null));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            var orderId = await db.Deliveries.Where(delivery => delivery.Id == deliveryId)
                .Select(delivery => delivery.OrderId)
                .SingleAsync();
            var fulfillment = await db.OrderFulfillments.SingleAsync(item => item.OrderId == orderId);
            fulfillment.StartPreparing(fulfillment.RestaurantId, _factory.Clock.UtcNow);
            fulfillment.MarkReady(fulfillment.RestaurantId, _factory.Clock.UtcNow);
            await db.SaveChangesAsync();
        }

        await AssertStatusAsync(
            HttpStatusCode.OK, agent.PostAsync($"/api/agent/deliveries/{deliveryId}/picked-up", null));
        return deliveryId;
    }

    // The Admin's routes live on the Admin host; the same use case runs here directly.
    private async Task EndFromTheAdminAsync(int deliveryId, string ending)
    {
        var adminId = await TestAdmin.AddAsync(_factory.Services);
        using var scope = _factory.Services.CreateScope();
        var orderId = await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Deliveries
            .Where(delivery => delivery.Id == deliveryId)
            .Select(delivery => delivery.OrderId)
            .SingleAsync();

        var result = await scope.ServiceProvider.GetRequiredService<EndDeliveryForAgentHandler>().Handle(
            ending == "Failed"
                ? new EndDeliveryForAgentCommand.Failed(
                    orderId, adminId, FulfillmentReasonCode.CustomerUnreachable, "Phone died")
                : new EndDeliveryForAgentCommand.Delivered(orderId, adminId, "The customer has the food"));

        Assert.True(result.IsSuccess, result.Error?.Code);
    }

    private static async Task AssertOverAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"Answered {response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("DeliveryTerminalStateException", problem.RootElement.GetProperty("errorCode").GetString());
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {response.StatusCode}: {body}");
        return JsonDocument.Parse(body);
    }

    private static async Task AssertStatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(
            response.StatusCode == expected,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }
}
