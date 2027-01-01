using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T5b, spec 014 "Acting for others": what changes between the moment an Admin's step reads and the moment it writes
/// refuses the step, and leaves nothing half done. Each test stops the Admin's save, and then does the other thing.
/// </summary>
public sealed class EndDeliveryRaceTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public EndDeliveryRaceTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Fact]
    public async Task When_the_agent_delivers_first_the_admins_failure_is_refused()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync(DeliveryStatus.OutForDelivery);

        await AssertConflictAsync(
            () => admin.PostAsJsonAsync(
                $"/api/orders/{orderId}/fail-delivery",
                new { reasonCode = "CustomerUnreachable", note = "Phone died" }),
            () => _factory.DeliverAsync(orderId, agentId));

        await AssertEndedByTheAgentAsync(admin, orderId, agentId, "Delivered");
    }

    [Fact]
    public async Task When_the_agent_fails_it_first_the_admins_delivered_is_refused()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync(DeliveryStatus.OutForDelivery);

        await AssertConflictAsync(
            () => admin.PostAsJsonAsync($"/api/orders/{orderId}/deliver", new { note = "They have the food" }),
            () => _factory.FailAsync(orderId, agentId));

        await AssertEndedByTheAgentAsync(admin, orderId, agentId, "Failed");
    }

    [Fact]
    public async Task Of_two_resolutions_at_once_one_is_kept()
    {
        using var first = _factory.CreateClientFor(await _factory.CreateAdminAsync("Nadia Adel"));
        using var second = _factory.CreateClientFor(await _factory.CreateAdminAsync("Omar Samir"));
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync();
        await _factory.FailAsync(orderId, agentId);
        var url = $"/api/orders/{orderId}/resolution";

        await AssertConflictAsync(
            () => first.PostAsJsonAsync(url, new { outcome = "CustomerReordered" }),
            () => second.AssertOkAsync(url, new { outcome = "CustomerNotReached" }));

        var resolution = (await first.GetJsonAsync($"/api/orders/{orderId}")).GetProperty("resolution");
        Assert.Equal("CustomerNotReached", resolution.GetProperty("outcome").GetString());
        Assert.Single(
            await first.ReadRecordAsync($"orderId={orderId}"), entry => entry.Action == "ResolutionRecorded");
    }

    // The agent's own end stands, and the Admin left no entry.
    private async Task AssertEndedByTheAgentAsync(HttpClient admin, int orderId, int agentId, string status)
    {
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal(status, order.GetProperty("delivery").GetProperty("status").GetString());
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(agentId));
        Assert.DoesNotContain(
            await admin.ReadRecordAsync($"orderId={orderId}"), entry => entry.Actor == "Admin");
    }

    // The Admin's step has read everything and written nothing when the other thing happens.
    private async Task AssertConflictAsync(Func<Task<HttpResponseMessage>> held, Func<Task> inBetween)
    {
        var hold = _factory.SaveGate.HoldNextSaveBeforeWriting();
        var request = held();
        await hold.Reached;
        await inBetween();
        hold.Release();

        using var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"Answered {response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("ConcurrencyConflict", problem.RootElement.GetProperty("errorCode").GetString());
    }
}
