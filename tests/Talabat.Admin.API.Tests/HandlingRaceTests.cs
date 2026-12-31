using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Tests.Shared;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T4b, spec 014: two Admins who press at the same moment can't both believe they are Handling an order, and a take
/// holds up no action. Each test stops the first take before it is finished, and then sends the other request.
/// </summary>
public sealed class HandlingRaceTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public HandlingRaceTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Fact]
    public async Task Of_two_admins_who_take_a_free_order_at_once_only_one_gets_it()
    {
        var (nadiaId, nadia) = await AdminAsync("Nadia Adel");
        var (_, omar) = await AdminAsync("Omar Samir");
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);

        await RaceAsync(orderId, nadia, omar, takeOverFromId: null);

        await AssertHandledByAsync(nadia, orderId, nadiaId);
        Assert.Single(await nadia.ReadRecordAsync($"orderId={orderId}"));
    }

    [Fact]
    public async Task Of_two_admins_who_take_over_from_the_same_admin_at_once_only_one_gets_it()
    {
        var (nadiaId, nadia) = await AdminAsync("Nadia Adel");
        var (_, omar) = await AdminAsync("Omar Samir");
        var (salmaId, salma) = await AdminAsync("Salma Fathy");
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        using (var taken = await TakeAsync(salma, orderId, takeOverFromId: null))
        {
            Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        }

        MoveClockTo(minute: 21);
        await RaceAsync(orderId, nadia, omar, takeOverFromId: salmaId);

        await AssertHandledByAsync(nadia, orderId, nadiaId);
        Assert.Equal(
            ["HandlingTakenOver", "HandlingTaken"],
            (await nadia.ReadRecordAsync($"orderId={orderId}")).Select(entry => entry.Action));
    }

    // Handling is a sign, not a lock: a take that has not finished holds up no Admin's action.
    [Fact]
    public async Task An_admins_action_is_not_held_up_by_a_take_in_progress()
    {
        var (_, nadia) = await AdminAsync("Nadia Adel");
        var (_, omar) = await AdminAsync("Omar Samir");
        var orderId = await UnansweredOrderAsync();
        await omar.AssertOkAsync($"/api/orders/{orderId}/accept");
        // A slow kitchen from 30.
        MoveClockTo(minute: 35);

        var hold = _factory.SaveGate.HoldNextSaveBeforeCommit();
        var take = TakeAsync(nadia, orderId, takeOverFromId: null);
        await hold.Reached;
        using var started = await omar.PostAsync($"/api/orders/{orderId}/start-preparing", null)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(take.IsCompleted);
        hold.Release();

        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        using var taken = await take;
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
    }

    // The first one wins, and the second one is told the winner's name.
    private async Task RaceAsync(int orderId, HttpClient first, HttpClient second, int? takeOverFromId)
    {
        var hold = _factory.SaveGate.HoldNextSaveBeforeWriting();
        var held = TakeAsync(first, orderId, takeOverFromId);
        await hold.Reached;
        var other = TakeAsync(second, orderId, takeOverFromId);
        await _factory.Services.WaitUntilBlockedAsync(connections: 1, orCompleted: other);
        hold.Release();

        using var won = await held;
        using var lost = await other;
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Conflict), (won.StatusCode, lost.StatusCode));
        var problem = await lost.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("OrderAlreadyHandled", problem.GetProperty("errorCode").GetString());
        Assert.Contains("Nadia Adel", problem.GetProperty("detail").GetString());
    }

    private void MoveClockTo(int minute) => _factory.Clock.Set(Evening.AddMinutes(minute));

    private async Task<(int Id, HttpClient Client)> AdminAsync(string fullName)
    {
        var id = await _factory.CreateAdminAsync(fullName);
        return (id, _factory.CreateClientFor(id));
    }

    // Placed at 0 by restaurant 1: unanswered at its Acceptance Deadline, 10.
    private Task<int> UnansweredOrderAsync()
    {
        MoveClockTo(minute: 0);
        return _factory.PlaceOrderAsync();
    }

    private static Task<HttpResponseMessage> TakeAsync(HttpClient admin, int orderId, int? takeOverFromId) =>
        admin.PostAsJsonAsync($"/api/orders/{orderId}/handling", new { takeOverFromId });

    private static async Task AssertHandledByAsync(HttpClient admin, int orderId, int adminId)
    {
        var page = await admin.GetJsonAsync("/api/orders/stuck?pageSize=50");
        var row = page.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == orderId);
        Assert.Equal(adminId, row.GetProperty("handledById").GetInt32());
    }
}
