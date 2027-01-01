using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// Design §4 test 33 (part): the assigned agent's own failure over HTTP (D8, BR-DEL-018; an Admin's is on the Admin
/// host). Before pickup the agent must release (409); after pickup the failure records its reason code and frees them.
/// </summary>
public sealed class FailEndpointTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public FailEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;

        // Building the first client starts the host, which seeds the agents and deliveries the tests read.
        _ = factory.CreateClient();
    }

    [Fact]
    public async Task Fail_before_pickup_returns_409_and_fail_after_pickup_records_the_reason_code()
    {
        // Agent B claims the pending delivery for real, so they are Busy as in production.
        var agent = CreateAgentClient(_factory.AgentBUserId);
        var deliveryId = _factory.PendingDeliveryId;
        Assert.Equal(HttpStatusCode.NoContent, (await agent.PutAsync("/api/agent/status/online", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null)).StatusCode);

        var early = await FailAsync(agent, deliveryId, new { reasonCode = "CustomerUnreachable" });

        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        using (var problem = JsonDocument.Parse(await early.Content.ReadAsStringAsync()))
        {
            Assert.Equal(
                "InvalidDeliveryStatusTransitionException",
                problem.RootElement.GetProperty("errorCode").GetString());
        }

        Assert.Equal("Assigned", await GetActiveStatusAsync(agent));
        Assert.Equal("Busy", await GetAgentStatusAsync(agent));

        Assert.Equal(
            HttpStatusCode.OK,
            (await agent.PostAsync($"/api/agent/deliveries/{deliveryId}/arrived-at-restaurant", null)).StatusCode);
        await MarkReadyAsync(deliveryId);
        Assert.Equal(
            HttpStatusCode.OK,
            (await agent.PostAsync($"/api/agent/deliveries/{deliveryId}/picked-up", null)).StatusCode);

        // D13: a code is valid only for its own action.
        var wrongCode = await FailAsync(agent, deliveryId, new { reasonCode = "KitchenIssue" });
        Assert.Equal(HttpStatusCode.BadRequest, wrongCode.StatusCode);

        var fail = await FailAsync(agent, deliveryId, new { reasonCode = "CustomerUnreachable", note = "No answer at the door" });

        Assert.Equal(HttpStatusCode.OK, fail.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync("/api/agent/deliveries/active")).StatusCode);
        Assert.Equal("Available", await GetAgentStatusAsync(agent));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var delivery = await db.Deliveries.AsNoTracking().SingleAsync(d => d.Id == deliveryId);
        Assert.Equal("Failed", delivery.Status.ToString());
        Assert.Equal("CustomerUnreachable", delivery.FailureReasonCode.ToString());
        Assert.Equal("No answer at the door", delivery.FailureReason);
    }

    private static Task<HttpResponseMessage> FailAsync(HttpClient client, int deliveryId, object body) =>
        client.PostAsJsonAsync($"/api/agent/deliveries/{deliveryId}/fail", body);

    private HttpClient CreateAgentClient(int agentId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, agentId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "DeliveryAgent");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "delivery.api");
        return client;
    }

    private static async Task<string?> GetActiveStatusAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/agent/deliveries/active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("status").GetString();
    }

    private static async Task<string?> GetAgentStatusAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/agent/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("status").GetString();
    }

    /// <summary>The restaurant side of the Order Fulfillment runs on the Admin host; here the order is marked ready directly.</summary>
    private async Task MarkReadyAsync(int deliveryId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var orderId = await db.Deliveries.Where(d => d.Id == deliveryId).Select(d => d.OrderId).SingleAsync();
        var fulfillment = await db.OrderFulfillments.SingleAsync(f => f.OrderId == orderId);
        fulfillment.MarkReady(fulfillment.RestaurantId, DateTime.UtcNow);
        await db.SaveChangesAsync();
    }
}
