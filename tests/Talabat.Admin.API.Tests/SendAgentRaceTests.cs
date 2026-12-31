using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T5a, spec 014 "Acting for others": what changes between the moment a send reads and the moment it writes refuses
/// the send, and leaves nothing half done. Each test stops the send before it writes, and then does the other thing.
/// </summary>
public sealed class SendAgentRaceTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public SendAgentRaceTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Fact]
    public async Task When_the_chosen_agent_claims_another_order_first_the_first_agent_keeps_the_delivery()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var (orderId, holderId) = await ClaimedOrderAsync();
        var otherOrderId = await AcceptedOrderAsync();
        var chosenId = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 3);
        var before = await admin.ReadRecordAsync($"orderId={orderId}");

        await AssertConflictAsync(
            () => SendAsync(admin, orderId, chosenId, holderId),
            () => _factory.ClaimAsync(otherOrderId, chosenId));

        Assert.Equal(holderId, await HolderOfAsync(admin, orderId));
        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(holderId));
        Assert.Equal(chosenId, await HolderOfAsync(admin, otherOrderId));
        Assert.Equal(before, await admin.ReadRecordAsync($"orderId={orderId}"));
    }

    // Two active deliveries for one agent are also refused by an index. Going offline is seen by the agent's row alone.
    [Fact]
    public async Task When_the_chosen_agent_goes_offline_first_the_first_agent_keeps_the_delivery()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var (orderId, holderId) = await ClaimedOrderAsync();
        var chosenId = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 3);
        var before = await admin.ReadRecordAsync($"orderId={orderId}");

        await AssertConflictAsync(
            () => SendAsync(admin, orderId, chosenId, holderId),
            () => _factory.GoOfflineAsync(chosenId));

        Assert.Equal(holderId, await HolderOfAsync(admin, orderId));
        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(holderId));
        Assert.Equal(DeliveryAgentStatus.Offline, await _factory.AgentStatusAsync(chosenId));
        Assert.Equal(before, await admin.ReadRecordAsync($"orderId={orderId}"));
    }

    [Fact]
    public async Task When_someone_claims_the_delivery_first_they_keep_it_and_the_agent_to_be_sent_stays_free()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await AcceptedOrderAsync();
        var chosenId = await _factory.CreateSeenAgentAsync();
        var claimerId = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 3);

        await AssertConflictAsync(
            () => SendAsync(admin, orderId, chosenId),
            () => _factory.ClaimAsync(orderId, claimerId));

        Assert.Equal(claimerId, await HolderOfAsync(admin, orderId));
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(chosenId));
        Assert.DoesNotContain(
            await admin.ReadRecordAsync($"orderId={orderId}"), entry => entry.Action == "AgentSent");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_the_agent_being_replaced_moves_first_nothing_is_half_done(bool releases)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var (orderId, holderId) = await ClaimedOrderAsync();
        var chosenId = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 3);

        await AssertConflictAsync(
            () => SendAsync(admin, orderId, chosenId, holderId),
            () => releases ? _factory.ReleaseAsync(orderId, holderId) : _factory.ArriveAsync(orderId, holderId));

        Assert.Equal(releases ? null : holderId, await HolderOfAsync(admin, orderId));
        Assert.Equal(
            releases ? DeliveryAgentStatus.Available : DeliveryAgentStatus.Busy,
            await _factory.AgentStatusAsync(holderId));
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(chosenId));
        var entries = await admin.ReadRecordAsync($"orderId={orderId}");
        Assert.DoesNotContain(entries, entry => entry.Action == "AgentSent");
        Assert.DoesNotContain(entries, entry => entry.Action == "DeliveryReleased" && entry.Actor == "Admin");
    }

    // The send has read everything and written nothing when the other thing happens.
    private async Task AssertConflictAsync(Func<Task<HttpResponseMessage>> send, Func<Task> inBetween)
    {
        var hold = _factory.SaveGate.HoldNextSaveBeforeWriting();
        var held = send();
        await hold.Reached;
        await inBetween();
        hold.Release();

        using var response = await held;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"Answered {response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("ConcurrencyConflict", problem.RootElement.GetProperty("errorCode").GetString());
    }

    private void MoveClockTo(int minute) => _factory.Clock.Set(Evening.AddMinutes(minute));

    private static Task<HttpResponseMessage> SendAsync(
        HttpClient admin, int orderId, int agentId, int? releaseAgentId = null) =>
        admin.PostAsJsonAsync($"/api/orders/{orderId}/send-agent", new { agentId, releaseAgentId });

    private static async Task<int?> HolderOfAsync(HttpClient admin, int orderId)
    {
        var agent = (await admin.GetJsonAsync($"/api/orders/{orderId}")).GetProperty("agent");
        return agent.ValueKind == JsonValueKind.Null ? null : agent.GetProperty("id").GetInt32();
    }

    private async Task<int> AcceptedOrderAsync()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        return orderId;
    }

    private async Task<(int OrderId, int AgentId)> ClaimedOrderAsync()
    {
        var orderId = await AcceptedOrderAsync();
        var agentId = await _factory.CreateSeenAgentAsync();
        await _factory.ClaimAsync(orderId, agentId);
        return (orderId, agentId);
    }
}
