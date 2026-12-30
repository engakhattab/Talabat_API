using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// P8-T1, spec 014 "Availability log": the app's normal requests show when the agent was last there, and an Available
/// agent who was away for more than 15 minutes is not counted for that time.
/// </summary>
public sealed class AgentLastSeenTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly CustomWebApplicationFactory _factory;

    public AgentLastSeenTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo("00:00");
    }

    public static TheoryData<string, string, HttpStatusCode> AnyRequest => new()
    {
        { "GET", "/api/agent/status", HttpStatusCode.OK },
        { "GET", "/api/agent/me/application", HttpStatusCode.OK },
        { "GET", "/api/agent/deliveries/history", HttpStatusCode.OK },
        { "GET", "/api/agent/deliveries/active", HttpStatusCode.NotFound },
        { "PUT", "/api/agent/location", HttpStatusCode.BadRequest }
    };

    [Theory]
    [MemberData(nameof(AnyRequest))]
    public async Task Any_request_of_the_agent_sets_the_last_seen_time_even_one_that_is_refused(
        string method, string path, HttpStatusCode expected)
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;

        MoveClockTo("00:05");
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "PUT")
        {
            request.Content = JsonContent.Create(new { Latitude = "not a number" });
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(At("00:05"), (await ReadOpenPeriodAsync(agentId)).LastSeenAt);
    }

    [Fact]
    public async Task Going_online_is_being_seen()
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;

        var period = await ReadOpenPeriodAsync(agentId);

        Assert.Equal(DeliveryAgentStatus.Available, period.State);
        Assert.Equal(period.StartedAt, period.LastSeenAt);
    }

    [Fact]
    public async Task The_request_that_ends_a_period_is_seen_in_that_period_too()
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;

        MoveClockTo("00:05");
        await SendAsync(client, HttpMethod.Put, "/api/agent/status/offline");

        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Available, At("00:00"), At("00:05"), At("00:05")),
            (await _factory.ReadPeriodsAsync(agentId))[^2]);
    }

    [Fact]
    public async Task The_last_seen_time_moves_at_most_once_a_minute()
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;

        MoveClockTo("00:00:59");
        await PollAsync(client);
        Assert.Equal(At("00:00"), (await ReadOpenPeriodAsync(agentId)).LastSeenAt);

        MoveClockTo("00:01:00");
        await PollAsync(client);
        Assert.Equal(At("00:01:00"), (await ReadOpenPeriodAsync(agentId)).LastSeenAt);
    }

    [Fact]
    public async Task An_available_agent_back_after_exactly_15_minutes_stays_in_the_same_period()
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;

        MoveClockTo("00:15:00");
        await PollAsync(client);

        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Available, At("00:00"), At("00:15"), EndedAt: null),
            (await _factory.ReadPeriodsAsync(agentId))[^1]);
    }

    [Fact]
    public async Task An_available_agent_back_after_more_than_15_minutes_starts_a_new_period()
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;
        MoveClockTo("00:05");
        await PollAsync(client);

        MoveClockTo("00:20:01");
        await PollAsync(client);

        Assert.Equal(
            [
                new StoredPeriod(DeliveryAgentStatus.Available, At("00:00"), At("00:05"), At("00:05")),
                new StoredPeriod(DeliveryAgentStatus.Available, At("00:20:01"), At("00:20:01"), EndedAt: null)
            ],
            (await _factory.ReadPeriodsAsync(agentId)).TakeLast(2));
    }

    [Fact]
    public async Task A_busy_agent_with_a_locked_screen_stays_in_the_same_period()
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;
        var deliveryId = await _factory.CreatePendingDeliveryAsync();
        await SendAsync(client, HttpMethod.Post, $"/api/agent/deliveries/{deliveryId}/assign");

        MoveClockTo("00:40");
        await PollAsync(client);

        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Busy, At("00:00"), At("00:40"), EndedAt: null),
            (await _factory.ReadPeriodsAsync(agentId))[^1]);
    }

    [Fact]
    public async Task An_offline_agent_who_looks_in_after_hours_stays_in_the_same_period()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        using var client = _factory.CreateAgentClient(agentId);
        await PollAsync(client);

        MoveClockTo("05:00");
        await PollAsync(client);

        Assert.Equal(
            [new StoredPeriod(DeliveryAgentStatus.Offline, At("00:00"), At("05:00"), EndedAt: null)],
            await _factory.ReadPeriodsAsync(agentId));
    }

    /// <summary>What an Admin's release leaves behind: an Available period in which nobody has seen the agent.</summary>
    [Fact]
    public async Task An_agent_first_seen_within_15_minutes_of_being_freed_is_seen_in_that_period()
    {
        var agentId = await CreateAgentFreedByAnAdminAsync();
        using var client = _factory.CreateAgentClient(agentId);

        MoveClockTo("00:15:00");
        await PollAsync(client);

        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Available, At("00:00"), At("00:15"), EndedAt: null),
            (await _factory.ReadPeriodsAsync(agentId))[^1]);
    }

    /// <summary>
    /// The 15 minutes run from the start when there is no last-seen time. Otherwise an agent freed at night whose app
    /// is opened next morning would be counted for the whole night, which is what the rule exists to prevent.
    /// </summary>
    [Fact]
    public async Task An_agent_first_seen_more_than_15_minutes_after_being_freed_starts_a_new_period()
    {
        var agentId = await CreateAgentFreedByAnAdminAsync();
        using var client = _factory.CreateAgentClient(agentId);

        MoveClockTo("08:00");
        await PollAsync(client);

        Assert.Equal(
            [
                new StoredPeriod(DeliveryAgentStatus.Available, At("00:00"), LastSeenAt: null, At("00:00")),
                new StoredPeriod(DeliveryAgentStatus.Available, At("08:00"), At("08:00"), EndedAt: null)
            ],
            (await _factory.ReadPeriodsAsync(agentId)).TakeLast(2));
    }

    [Fact]
    public async Task Being_seen_never_writes_the_user_row()
    {
        var (agentId, agent) = await CreateAvailableAgentAsync();
        using var client = agent;
        var before = await ReadRowVersionAsync(agentId);

        MoveClockTo("00:05");
        await PollAsync(client);
        MoveClockTo("01:00");
        await PollAsync(client);

        Assert.Equal(before, await ReadRowVersionAsync(agentId));
    }

    private static DateTime At(string sinceTheEvening) => Evening + TimeSpan.Parse(sinceTheEvening);

    private void MoveClockTo(string sinceTheEvening) => _factory.Clock.Set(At(sinceTheEvening));

    private async Task<(int AgentId, HttpClient Client)> CreateAvailableAgentAsync()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        var client = _factory.CreateAgentClient(agentId);
        await SendAsync(client, HttpMethod.Put, "/api/agent/status/online");
        return (agentId, client);
    }

    private async Task<int> CreateAgentFreedByAnAdminAsync()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        (await db.Users.SingleAsync(user => user.Id == agentId)).GoOnline();
        await db.SaveChangesAsync();
        return agentId;
    }

    /// <summary>What the Delivery app does every few seconds while it is on screen.</summary>
    private static Task PollAsync(HttpClient client) => SendAsync(client, HttpMethod.Get, "/api/agent/status");

    private static async Task SendAsync(HttpClient client, HttpMethod method, string path)
    {
        using var response = await client.SendAsync(new HttpRequestMessage(method, path));
        Assert.True(response.IsSuccessStatusCode, $"{method} {path} answered {response.StatusCode}.");
    }

    private async Task<StoredPeriod> ReadOpenPeriodAsync(int agentId) =>
        Assert.Single(await _factory.ReadPeriodsAsync(agentId), period => period.EndedAt is null);

    private async Task<byte[]> ReadRowVersionAsync(int agentId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == agentId)
            .Select(user => user.RowVersion)
            .SingleAsync();
    }
}
