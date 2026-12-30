using System.Net;
using System.Net.Http.Json;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// P8-T1, spec 014 "Availability log", ADR-0004: every change of a Delivery Agent's Availability ends one period and
/// starts the next, in the same transaction as the change.
/// </summary>
public sealed class AvailabilityLogTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly CustomWebApplicationFactory _factory;

    public AvailabilityLogTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Fact]
    public async Task Each_state_change_ends_one_period_and_starts_the_next()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        var deliveryId = await _factory.CreatePendingDeliveryAsync();
        using var agent = _factory.CreateAgentClient(agentId);

        MoveClockTo(minute: 1);
        await AssertStatusAsync(HttpStatusCode.NoContent, agent.PutAsync("/api/agent/status/online", null));
        MoveClockTo(minute: 2);
        await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null));
        MoveClockTo(minute: 3);
        await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync($"/api/agent/deliveries/{deliveryId}/release", null));
        MoveClockTo(minute: 4);
        await AssertStatusAsync(HttpStatusCode.NoContent, agent.PutAsync("/api/agent/status/offline", null));

        Assert.Equal(
            [
                (DeliveryAgentStatus.Offline, At(0), At(1)),
                (DeliveryAgentStatus.Available, At(1), At(2)),
                (DeliveryAgentStatus.Busy, At(2), At(3)),
                (DeliveryAgentStatus.Available, At(3), At(4)),
                (DeliveryAgentStatus.Offline, At(4), null)
            ],
            await ReadStatesAsync(agentId));
    }

    [Fact]
    public async Task A_request_that_does_not_change_the_state_starts_no_period()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        using var agent = _factory.CreateAgentClient(agentId);
        MoveClockTo(minute: 1);
        await AssertStatusAsync(HttpStatusCode.NoContent, agent.PutAsync("/api/agent/status/online", null));

        MoveClockTo(minute: 2);
        await AssertStatusAsync(HttpStatusCode.NoContent, agent.PutAsync("/api/agent/status/online", null));
        MoveClockTo(minute: 3);
        await AssertStatusAsync(
            HttpStatusCode.OK,
            agent.PutAsJsonAsync("/api/agent/me/profile", new { FullName = "New Name", PhoneNumber = "+201000000001" }));

        Assert.Equal(
            [(DeliveryAgentStatus.Offline, At(0), At(1)), (DeliveryAgentStatus.Available, At(1), null)],
            await ReadStatesAsync(agentId));
    }

    [Fact]
    public async Task A_claim_that_loses_the_race_leaves_the_loser_in_their_open_period()
    {
        var loserId = await _factory.CreateApprovedAgentAsync();
        var winnerId = await _factory.CreateApprovedAgentAsync();
        var deliveryId = await _factory.CreatePendingDeliveryAsync();
        using var loser = _factory.CreateAgentClient(loserId);
        using var winner = _factory.CreateAgentClient(winnerId);
        MoveClockTo(minute: 1);
        await AssertStatusAsync(HttpStatusCode.NoContent, loser.PutAsync("/api/agent/status/online", null));
        await AssertStatusAsync(HttpStatusCode.NoContent, winner.PutAsync("/api/agent/status/online", null));

        MoveClockTo(minute: 2);
        var hold = _factory.SaveGate.HoldNextSaveBeforeWriting();
        var lateClaim = loser.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null);
        await hold.Reached;
        await AssertStatusAsync(HttpStatusCode.OK, winner.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null));
        hold.Release();

        await AssertStatusAsync(HttpStatusCode.Conflict, lateClaim);
        Assert.Equal(
            [(DeliveryAgentStatus.Offline, At(0), At(1)), (DeliveryAgentStatus.Available, At(1), null)],
            await ReadStatesAsync(loserId));
        Assert.Equal(
            [
                (DeliveryAgentStatus.Offline, At(0), At(1)),
                (DeliveryAgentStatus.Available, At(1), At(2)),
                (DeliveryAgentStatus.Busy, At(2), null)
            ],
            await ReadStatesAsync(winnerId));
    }

    [Fact]
    public async Task An_applicant_who_is_not_approved_has_no_period()
    {
        using var applicant = _factory.CreateAgentClient(_factory.PendingApplicantUserId);

        await AssertStatusAsync(HttpStatusCode.OK, applicant.GetAsync("/api/agent/me/application"));

        Assert.Empty(await _factory.ReadPeriodsAsync(_factory.PendingApplicantUserId));
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private async Task<IEnumerable<(DeliveryAgentStatus, DateTime, DateTime?)>> ReadStatesAsync(int agentId) =>
        (await _factory.ReadPeriodsAsync(agentId)).Select(period => (period.State, period.StartedAt, period.EndedAt));

    private static async Task AssertStatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(
            expected == response.StatusCode,
            $"Expected {expected} but got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }
}
