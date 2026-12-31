using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Infrastructure.Persistence;
using Talabat.Application.Abstractions;
using Talabat.Application.DeliveryAgents.GoOffline;
using Talabat.Application.DeliveryAgents.GoOnline;

namespace Talabat.Admin.API.Tests;

/// <summary>P8-T4a, spec 014 "Stuck Orders and Handling": Tonight's counts, read over <c>GET /api/overview</c>.</summary>
public sealed class OverviewOrderTests : IClassFixture<EveryStage>
{
    private readonly EveryStage _stages;

    public OverviewOrderTests(EveryStage stages)
    {
        _stages = stages;
    }

    /// <summary>Stuck or not: at 10:09 nothing is stuck, and a day later every order that can be is.</summary>
    [Theory]
    [InlineData("2026-12-30T10:09:00Z")]
    [InlineData("2026-12-31T12:00:00Z")]
    public async Task Orders_moving_are_counted_by_the_status_the_customer_sees(string now)
    {
        _stages.Factory.Clock.Set(DateTimeOffset.Parse(now).UtcDateTime);
        using var admin = _stages.Factory.CreateClientFor(_stages.AdminId);

        var overview = await admin.GetJsonAsync("/api/overview");

        // Delivered, Rejected, both Cancelled and the failed delivery have ended.
        Assert.Equal(
            """{"placed":1,"accepted":3,"preparing":3,"readyForPickup":3,"onTheWay":2}""",
            overview.GetProperty("ordersMoving").GetRawText());
        Assert.Equal(
            ["agents", "applicantsWaiting", "ordersMoving"],
            overview.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_overview_needs_admin_access()
    {
        await _stages.Factory.AssertOnlyAdminsCanGetAsync("/api/overview");
    }
}

/// <summary>
/// The counts of people. The database is shared by these tests, so each one measures what its own arrangement adds.
/// </summary>
public sealed class OverviewPeopleTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Noon = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public OverviewPeopleTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Fact]
    public async Task An_available_agent_is_free_while_seen_in_the_last_15_minutes_of_their_open_period()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var later = Noon.AddMinutes(15);
        var before = await FreeAsync(admin, later);
        _factory.Clock.Set(Noon);

        var seen = await _factory.CreateAvailableAgentAsync();
        await SeenAsync(seen);
        await _factory.CreateAvailableAgentAsync(); // Never seen.
        var back = await _factory.CreateAvailableAgentAsync(); // Seen only in a period that has ended.
        await SeenAsync(back);
        await GoOfflineAsync(back);
        await _factory.RunAsync<GoOnlineHandler, bool>(handler => handler.Handle(new GoOnlineCommand(back)));
        var offline = await _factory.CreateAvailableAgentAsync();
        await GoOfflineAsync(offline);
        await SeenAsync(offline);
        var suspended = await _factory.CreateAvailableAgentAsync();
        await admin.AssertOkAsync(
            $"/api/delivery-agent-applications/{suspended}/suspend", new { note = "Missed three pickups" });
        await SeenAsync(suspended);

        Assert.Equal(before + 1, await FreeAsync(admin, later));
        Assert.Equal(before, await FreeAsync(admin, later.AddSeconds(1)));
    }

    [Fact]
    public async Task A_deleted_agent_is_not_free()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        _factory.Clock.Set(Noon);
        var agentId = await _factory.CreateAvailableAgentAsync();
        await SeenAsync(agentId);
        var before = await FreeAsync(admin, Noon);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(
                "UPDATE [AspNetUsers] SET [IsDeleted] = 1 WHERE [Id] = {0}", agentId));
        }

        Assert.Equal(before - 1, await FreeAsync(admin, Noon));
    }

    [Fact]
    public async Task A_busy_agent_is_on_the_road_however_long_unseen()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var before = await AgentsAsync(admin);
        _factory.Clock.Set(Noon);
        var agentId = await _factory.CreateAvailableAgentAsync();
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        await _factory.ClaimAsync(orderId, agentId);

        _factory.Clock.Set(Noon.AddHours(5));
        var after = await AgentsAsync(admin);

        Assert.Equal(before.OnTheRoad + 1, after.OnTheRoad);
    }

    [Fact]
    public async Task Applicants_waiting_are_the_pending_applications()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var applicantId = await _factory.CreateApplicantAsync();
        var waiting = await WaitingAsync(admin);
        var pending = await admin.GetJsonAsync("/api/delivery-agent-applications?status=Pending");
        Assert.Equal(pending.GetArrayLength(), waiting);

        await admin.AssertOkAsync($"/api/delivery-agent-applications/{applicantId}/approve");

        Assert.Equal(waiting - 1, await WaitingAsync(admin));
    }

    private async Task SeenAsync(int agentId)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IAgentLastSeenRecorder>().RecordAsync(agentId);
    }

    private Task GoOfflineAsync(int agentId) =>
        _factory.RunAsync<GoOfflineHandler, bool>(handler => handler.Handle(new GoOfflineCommand(agentId)));

    private async Task<int> FreeAsync(HttpClient admin, DateTime now)
    {
        _factory.Clock.Set(now);
        return (await AgentsAsync(admin)).Free;
    }

    private static async Task<(int Free, int OnTheRoad)> AgentsAsync(HttpClient admin)
    {
        var agents = (await admin.GetJsonAsync("/api/overview")).GetProperty("agents");
        return (agents.GetProperty("free").GetInt32(), agents.GetProperty("onTheRoad").GetInt32());
    }

    private static async Task<int> WaitingAsync(HttpClient admin) =>
        (await admin.GetJsonAsync("/api/overview")).GetProperty("applicantsWaiting").GetInt32();
}
