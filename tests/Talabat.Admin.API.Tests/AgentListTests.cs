using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T5a, spec 014 "Acting for others": <c>GET /api/agents</c>, which is also the choice for sending. Every test has
/// its own database, so a whole list can be asserted.
/// </summary>
public sealed class AgentListTests : IDisposable
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory = new();
    private readonly HttpClient _admin;

    public AgentListTests()
    {
        using var _ = _factory.CreateClient();
        _admin = _factory.CreateClientFor(_factory.AdminUserId);
        MoveClockTo(minute: 0);
    }

    public void Dispose()
    {
        _admin.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task The_free_list_holds_only_agents_who_can_be_sent_the_most_recently_seen_first()
    {
        var tooLongAgo = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 1);
        var justInTime = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 10);
        var firstOfTwo = await _factory.CreateSeenAgentAsync();
        var secondOfTwo = await _factory.CreateSeenAgentAsync();
        await _factory.CreateAvailableAgentAsync(); // Never seen.
        var offline = await _factory.CreateSeenAgentAsync();
        await _factory.GoOfflineAsync(offline);
        await _factory.SeenAsync(offline);
        var busy = await _factory.CreateSeenAgentAsync();
        var orderId = await _factory.PlaceOrderAsync();
        await _admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        await _factory.ClaimAsync(orderId, busy);
        await _factory.SeenAsync(busy);
        var suspended = await _factory.CreateSeenAgentAsync();
        await _admin.AssertOkAsync(
            $"/api/delivery-agent-applications/{suspended}/suspend", new { note = "Missed three pickups" });
        await _factory.SeenAsync(suspended);
        var deleted = await _factory.CreateSeenAgentAsync();
        await DeleteAsync(deleted);
        await _factory.CreateApplicantAsync();
        MoveClockTo(minute: 12);
        var latest = await _factory.CreateSeenAgentAsync();

        MoveClockTo(minute: 16);
        var page = await ListAsync("free=true");

        Assert.Equal([latest, firstOfTwo, secondOfTwo, justInTime], Ids(page));
        Assert.Equal(4, page.GetProperty("totalCount").GetInt32());
        var overview = await _admin.GetJsonAsync("/api/overview");
        Assert.Equal(4, overview.GetProperty("agents").GetProperty("free").GetInt32());
        Assert.DoesNotContain(tooLongAgo, Ids(page));
    }

    [Fact]
    public async Task Without_a_filter_every_approved_agent_is_listed_and_the_never_seen_last()
    {
        var neverSeen = await _factory.CreateAvailableAgentAsync();
        MoveClockTo(minute: 1);
        var seenEarlier = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 30);
        var free = await _factory.CreateSeenAgentAsync();
        var offlineSeenNow = await _factory.CreateSeenAgentAsync();
        await _factory.GoOfflineAsync(offlineSeenNow);
        await _factory.SeenAsync(offlineSeenNow);
        await _factory.CreateApplicantAsync();
        var deleted = await _factory.CreateSeenAgentAsync();
        await DeleteAsync(deleted);
        // The two agents every test database starts with.
        var seeded = new[] { _factory.ApprovedDeliveryAgentUserId, _factory.BusyDeliveryAgentUserId };

        var all = await ListAsync();
        var others = await ListAsync("free=false");

        Assert.Equal([free, offlineSeenNow, seenEarlier, .. seeded, neverSeen], Ids(all));
        Assert.Equal(6, all.GetProperty("totalCount").GetInt32());
        Assert.Equal([offlineSeenNow, seenEarlier, .. seeded, neverSeen], Ids(others));
        Assert.Equal(5, others.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task A_row_shows_the_agent_and_when_their_app_last_asked()
    {
        var agentId = await _factory.CreateAvailableAgentAsync("Dalia Magdy");
        var email = await _factory.SetPhoneNumberAsync(agentId, "+201111111111");
        MoveClockTo(minute: 3);
        await _factory.SeenAsync(agentId);

        var row = Assert.Single((await ListAsync("free=true")).GetProperty("items").EnumerateArray());

        Assert.Equal(
            ["email", "fullName", "id", "lastSeenAt", "phoneNumber", "status", "vehicleType"],
            row.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            (agentId, "Dalia Magdy", "+201111111111", email, "Motorcycle", "Available", At(3)),
            (
                row.GetProperty("id").GetInt32(),
                row.GetProperty("fullName").GetString()!,
                row.GetProperty("phoneNumber").GetString()!,
                row.GetProperty("email").GetString()!,
                row.GetProperty("vehicleType").GetString()!,
                row.GetProperty("status").GetString()!,
                row.GetProperty("lastSeenAt").GetDateTime()));

        await _factory.GoOfflineAsync(agentId);
        var after = (await ListAsync()).GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == agentId);
        Assert.Equal("Offline", after.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("lastSeenAt").ValueKind);
    }

    [Fact]
    public async Task The_list_is_paged_with_the_real_total_and_a_clamped_page()
    {
        await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 1);
        var newest = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 2);

        var first = await ListAsync("free=true&pageSize=1");
        var clamped = await ListAsync("page=0&pageSize=500");

        Assert.Equal([newest], Ids(first));
        Assert.Equal((1, 1, 2), first.Paging());
        Assert.Equal((1, 50, 4), clamped.Paging());
    }

    [Fact]
    public async Task An_unreadable_filter_is_refused()
    {
        using var response = await _admin.GetAsync("/api/agents?free=maybe");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ValidationFailed", problem.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Listing_agents_needs_admin_access()
    {
        await _factory.AssertOnlyAdminsCanGetAsync("/api/agents");
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private Task<JsonElement> ListAsync(string filter = "") => _admin.GetJsonAsync($"/api/agents?{filter}");

    private static IEnumerable<int> Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).ToList();

    private async Task DeleteAsync(int userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(
            "UPDATE [AspNetUsers] SET [IsDeleted] = 1 WHERE [Id] = {0}", userId));
    }
}
