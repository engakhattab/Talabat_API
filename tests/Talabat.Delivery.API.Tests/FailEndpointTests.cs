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
/// Design §4 test 33 (part): delivery failure over HTTP (D8, BR-DEL-018). Before pickup the agent must release
/// (409); after pickup the failure records its reason code and frees the agent.
/// </summary>
public sealed class FailEndpointTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public FailEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        _client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, factory.DeliveryAgentUserId.ToString());
        _client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "DeliveryAgent");
        _client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "delivery.api");
    }

    [Fact]
    public async Task Fail_before_pickup_returns_409_and_fail_after_pickup_records_the_reason_code()
    {
        var early = await FailAsync(new { reasonCode = "CustomerUnreachable" });

        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        using (var problem = JsonDocument.Parse(await early.Content.ReadAsStringAsync()))
        {
            Assert.Equal(
                "InvalidDeliveryStatusTransitionException",
                problem.RootElement.GetProperty("errorCode").GetString());
        }

        Assert.Equal("Assigned", await GetActiveStatusAsync());

        Assert.Equal(
            HttpStatusCode.OK,
            (await _client.PostAsync($"/api/agent/deliveries/{_factory.DeliveryId}/arrived-at-restaurant", null)).StatusCode);
        await MarkReadyAsync();
        Assert.Equal(
            HttpStatusCode.OK,
            (await _client.PostAsync($"/api/agent/deliveries/{_factory.DeliveryId}/picked-up", null)).StatusCode);

        var fail = await FailAsync(new { reasonCode = "CustomerUnreachable", note = "No answer at the door" });

        Assert.Equal(HttpStatusCode.OK, fail.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/agent/deliveries/active")).StatusCode);
        Assert.Equal("Available", await GetAgentStatusAsync());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var delivery = await db.Deliveries.AsNoTracking().SingleAsync(d => d.Id == _factory.DeliveryId);
        Assert.Equal("Failed", delivery.Status.ToString());
        Assert.Equal("CustomerUnreachable", delivery.FailureReasonCode.ToString());
        Assert.Equal("No answer at the door", delivery.FailureReason);
    }

    [Fact]
    public async Task Fail_with_a_code_of_another_action_returns_400()
    {
        var response = await FailAsync(new { reasonCode = "KitchenIssue" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private Task<HttpResponseMessage> FailAsync(object body) =>
        _client.PostAsJsonAsync($"/api/agent/deliveries/{_factory.DeliveryId}/fail", body);

    private async Task<string?> GetActiveStatusAsync()
    {
        var response = await _client.GetAsync("/api/agent/deliveries/active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("status").GetString();
    }

    private async Task<string?> GetAgentStatusAsync()
    {
        var response = await _client.GetAsync("/api/agent/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("status").GetString();
    }

    /// <summary>The restaurant side of the Order Fulfillment runs on the Admin host; here the order is marked ready directly.</summary>
    private async Task MarkReadyAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var fulfillment = await db.OrderFulfillments.SingleAsync(f => f.OrderId == _factory.OrderId);
        fulfillment.MarkReady(fulfillment.RestaurantId, DateTime.UtcNow);
        await db.SaveChangesAsync();
    }
}
