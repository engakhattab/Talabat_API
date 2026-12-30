using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// P8-T1, spec 014: the app polls while its agent claims, and a poll must never make a claim fail, nor be lost in a
/// deadlock with it. Each test forces one order of events. The clock jumps during a claim only to make the poll do its
/// larger write, starting a new period.
/// </summary>
public sealed class ClaimAndPollRaceTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly CustomWebApplicationFactory _factory;

    public ClaimAndPollRaceTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(25)]
    public async Task A_poll_between_reading_and_writing_a_claim_does_not_make_it_fail(int pollMinute)
    {
        var (agentId, client, deliveryId) = await ArrangeAvailableAgentAndDeliveryAsync();
        using var agent = client;

        var hold = _factory.SaveGate.HoldNextSaveBeforeWriting();
        var claim = agent.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null);
        await hold.Reached;
        MoveClockTo(pollMinute);
        await AssertOkAsync(PollAsync(agent));
        hold.Release();

        await AssertOkAsync(claim);
        var periods = await _factory.ReadPeriodsAsync(agentId);
        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Busy, At(pollMinute), At(pollMinute), EndedAt: null),
            periods[^1]);
        Assert.Equal(
            new StoredPeriod(
                DeliveryAgentStatus.Available, pollMinute > 15 ? At(pollMinute) : At(0), At(pollMinute), At(pollMinute)),
            periods[^2]);
        Assert.Single(periods, period => period.EndedAt is null);
        Assert.Empty(_factory.LostSightings.Warnings);
    }

    [Fact]
    public async Task A_poll_that_meets_a_claim_being_saved_waits_and_does_not_make_it_fail()
    {
        var (agentId, client, deliveryId) = await ArrangeAvailableAgentAndDeliveryAsync();
        using var agent = client;

        var hold = _factory.SaveGate.HoldNextSaveBeforeCommit();
        var claim = agent.PostAsync($"/api/agent/deliveries/{deliveryId}/assign", null);
        await hold.Reached;
        MoveClockTo(minute: 25);
        var poll = PollAsync(agent);
        await WaitUntilBlockedAsync(connections: 1);
        hold.Release();

        await AssertOkAsync(claim);
        await AssertOkAsync(poll);
        Assert.Equal(
            [
                new StoredPeriod(DeliveryAgentStatus.Available, At(0), At(0), At(25)),
                new StoredPeriod(DeliveryAgentStatus.Busy, At(25), At(25), EndedAt: null)
            ],
            (await _factory.ReadPeriodsAsync(agentId)).TakeLast(2));
        Assert.Empty(_factory.LostSightings.Warnings);
    }

    [Fact]
    public async Task Polls_that_arrive_together_after_an_absence_start_one_period()
    {
        var (agentId, client, _) = await ArrangeAvailableAgentAndDeliveryAsync();
        using var agent = client;

        MoveClockTo(minute: 25);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => AssertOkAsync(PollAsync(agent))));

        Assert.Equal(
            [
                new StoredPeriod(DeliveryAgentStatus.Available, At(0), At(0), At(0)),
                new StoredPeriod(DeliveryAgentStatus.Available, At(25), At(25), EndedAt: null)
            ],
            (await _factory.ReadPeriodsAsync(agentId)).Where(period => period.State == DeliveryAgentStatus.Available));
        Assert.Empty(_factory.LostSightings.Warnings);
    }

    /// <summary>
    /// Both polls find the last sighting more than a minute old. The first one to write moves the time, and the second
    /// one must then leave it alone.
    /// </summary>
    [Fact]
    public async Task Polls_that_arrive_together_move_the_last_seen_time_once()
    {
        var (agentId, client, _) = await ArrangeAvailableAgentAndDeliveryAsync();
        using var agent = client;
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var periodId = await db.AvailabilityPeriods
            .Where(period => period.AgentId == agentId && period.EndedAt == null)
            .Select(period => period.Id)
            .SingleAsync();

        // Others can still read the period, but they can't write it until this transaction ends.
        await using var holding = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"""
            DECLARE @seen datetime2;
            SELECT @seen = [LastSeenAt] FROM [AvailabilityPeriods] WITH (UPDLOCK) WHERE [Id] = {periodId};
            """);
        MoveClockTo(minute: 5);
        var first = PollAsync(agent);
        await WaitUntilBlockedAsync(connections: 1);
        _factory.Clock.Set(At(5).AddSeconds(30));
        var second = PollAsync(agent);
        await WaitUntilBlockedAsync(connections: 2);
        await holding.CommitAsync();
        await AssertOkAsync(first);
        await AssertOkAsync(second);

        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Available, At(0), At(5), EndedAt: null),
            (await _factory.ReadPeriodsAsync(agentId))[^1]);
        Assert.Empty(_factory.LostSightings.Warnings);
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private async Task<(int AgentId, HttpClient Agent, int DeliveryId)> ArrangeAvailableAgentAndDeliveryAsync()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        var deliveryId = await _factory.CreatePendingDeliveryAsync();
        var agent = _factory.CreateAgentClient(agentId);
        using var online = await agent.PutAsync("/api/agent/status/online", null);
        Assert.Equal(HttpStatusCode.NoContent, online.StatusCode);
        return (agentId, agent, deliveryId);
    }

    private static Task<HttpResponseMessage> PollAsync(HttpClient agent) => agent.GetAsync("/api/agent/status");

    private static async Task AssertOkAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>Returns once SQL Server reports this many connections to the database waiting for a lock.</summary>
    private async Task WaitUntilBlockedAsync(int connections)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(20))
        {
            var blocked = await db.Database
                .SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value]
                    FROM sys.dm_tran_locks
                    WHERE [resource_database_id] = DB_ID() AND [request_status] = 'WAIT'
                    """)
                .SingleAsync();
            if (blocked >= connections)
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.Fail($"There were never {connections} connections waiting, so the requests did not meet.");
    }
}
