using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T4a: an order that waits for an agent is counted from its last Release, which only the Record remembers, and the
/// limits come from configuration.
/// </summary>
public sealed class StuckOrderReleaseTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public StuckOrderReleaseTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_agent_is_counted_from_the_last_release_after_the_food_was_ready(bool byAdmin)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();
        var orderId = await ClaimedAsync(_factory, admin, agentId);
        await ReadyAsync(_factory, admin, orderId);

        await ReleaseAsync(20);

        Assert.Null(await FindAsync(_factory, admin, orderId, Evening.AddMinutes(25).AddTicks(-1)));
        AssertNoAgent(await FindAsync(_factory, admin, orderId, Evening.AddMinutes(25)), since: 20);

        _factory.Clock.Set(Evening.AddMinutes(30));
        await _factory.ClaimAsync(orderId, agentId);
        await ReleaseAsync(40);

        AssertNoAgent(await FindAsync(_factory, admin, orderId, Evening.AddMinutes(45)), since: 40);

        async Task ReleaseAsync(int minute)
        {
            _factory.Clock.Set(Evening.AddMinutes(minute));
            if (byAdmin)
            {
                await admin.AssertOkAsync($"/api/orders/{orderId}/release-agent");
            }
            else
            {
                await _factory.ReleaseAsync(orderId, agentId);
            }
        }
    }

    [Fact]
    public async Task A_release_before_the_food_was_ready_does_not_move_the_moment()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();
        var orderId = await ClaimedAsync(_factory, admin, agentId);
        _factory.Clock.Set(Evening.AddMinutes(3));
        await _factory.ReleaseAsync(orderId, agentId);
        await ReadyAsync(_factory, admin, orderId);

        AssertNoAgent(await FindAsync(_factory, admin, orderId, Evening.AddMinutes(10)), since: 5);
    }

    // Claimed at 2 and ready at 25, so stuck from 25: after an order that became stuck at 20, between claim + 15 and then.
    [Fact]
    public async Task An_agent_who_claimed_early_is_listed_from_the_food_being_ready()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();
        var early = await ClaimedAsync(_factory, admin, agentId);
        _factory.Clock.Set(Evening.AddMinutes(10));
        var unanswered = await _factory.PlaceOrderAsync(); // Its Acceptance Deadline is 20.
        _factory.Clock.Set(Evening.AddMinutes(24));
        await admin.AssertOkAsync($"/api/orders/{early}/start-preparing");
        _factory.Clock.Set(Evening.AddMinutes(25));
        await admin.AssertOkAsync($"/api/orders/{early}/mark-ready");

        _factory.Clock.Set(Evening.AddMinutes(26));
        var rows = (await admin.GetJsonAsync("/api/orders/stuck?pageSize=50")).GetProperty("items").EnumerateArray()
            .Where(row => row.GetProperty("id").GetInt32() == early || row.GetProperty("id").GetInt32() == unanswered)
            .Select(row => (
                row.GetProperty("id").GetInt32(),
                row.GetProperty("waitingSince").GetDateTime(),
                row.GetProperty("problemBeganAt").GetDateTime()));

        Assert.Equal(
            [(unanswered, Evening.AddMinutes(10), Evening.AddMinutes(20)),
                (early, Evening.AddMinutes(2), Evening.AddMinutes(25))],
            rows);
    }

    [Fact]
    public async Task A_limit_changed_in_configuration_changes_the_result()
    {
        await using var factory = new AdminWebApplicationFactory
        {
            Settings = new Dictionary<string, string> { ["StuckOrders:NoAgent"] = "00:12:00" }
        };
        using var starter = factory.CreateClient(); // Starting the host creates the Admin.
        using var admin = factory.CreateClientFor(factory.AdminUserId);
        var orderId = await AcceptedAsync(factory, admin);
        await ReadyAsync(factory, admin, orderId);

        // The default of 5 minutes would have listed it at 19:10.
        Assert.Null(await FindAsync(factory, admin, orderId, Evening.AddMinutes(17).AddTicks(-1)));
        AssertNoAgent(await FindAsync(factory, admin, orderId, Evening.AddMinutes(17)), since: 5, limit: 12);
    }

    // Placed at minute 0 and accepted at 1.
    private static async Task<int> AcceptedAsync(AdminWebApplicationFactory factory, HttpClient admin)
    {
        factory.Clock.Set(Evening);
        var orderId = await factory.PlaceOrderAsync();
        factory.Clock.Set(Evening.AddMinutes(1));
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        return orderId;
    }

    // Then claimed at 2.
    private static async Task<int> ClaimedAsync(AdminWebApplicationFactory factory, HttpClient admin, int agentId)
    {
        var orderId = await AcceptedAsync(factory, admin);
        factory.Clock.Set(Evening.AddMinutes(2));
        await factory.ClaimAsync(orderId, agentId);
        return orderId;
    }

    // Ready at 5.
    private static async Task ReadyAsync(AdminWebApplicationFactory factory, HttpClient admin, int orderId)
    {
        factory.Clock.Set(Evening.AddMinutes(4));
        await admin.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
        factory.Clock.Set(Evening.AddMinutes(5));
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
    }

    private static async Task<JsonElement?> FindAsync(
        AdminWebApplicationFactory factory, HttpClient admin, int orderId, DateTime now)
    {
        factory.Clock.Set(now);
        var page = await admin.GetJsonAsync("/api/orders/stuck?pageSize=50");
        return page.GetProperty("items").EnumerateArray()
            .Where(row => row.GetProperty("id").GetInt32() == orderId)
            .Select(row => (JsonElement?)row)
            .SingleOrDefault();
    }

    private static void AssertNoAgent(JsonElement? row, int since, int limit = 5)
    {
        Assert.NotNull(row);
        Assert.Equal(
            ("NoAgent", Evening.AddMinutes(since), Evening.AddMinutes(since + limit)),
            (row.Value.GetProperty("problem").GetString(),
                row.Value.GetProperty("waitingSince").GetDateTime(),
                row.Value.GetProperty("problemBeganAt").GetDateTime()));
        // A time read from the Record must say it is UTC, like the others.
        Assert.EndsWith("Z", row.Value.GetProperty("waitingSince").GetString());
    }
}
