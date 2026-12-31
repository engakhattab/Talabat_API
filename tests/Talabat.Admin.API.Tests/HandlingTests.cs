using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.StartPreparing;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T4b, spec 014 "Stuck Orders and Handling": which Admin is looking after a Stuck Order, as
/// <c>GET /api/orders/stuck</c> shows it.
/// </summary>
public sealed class HandlingTests : IClassFixture<AdminWebApplicationFactory>
{
    private const string Nadia = "Nadia Adel";
    private const string Omar = "Omar Samir";

    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public HandlingTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Starting_to_prepare_a_slow_order_puts_the_admins_name_on_it(bool someoneElseHasIt)
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/release-agent");
            Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        }

        MoveClockTo(minute: 36);
        await omar.AssertOkAsync($"/api/orders/{orderId}/start-preparing");

        Assert.Equal((omarId, Omar), await HandlerOfAsync(nadia, orderId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Releasing_the_agent_of_a_slow_order_puts_the_admins_name_on_it(bool someoneElseHasIt)
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
            Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        }

        MoveClockTo(minute: 36);
        await omar.AssertOkAsync($"/api/orders/{orderId}/release-agent");

        Assert.Equal((omarId, Omar), await HandlerOfAsync(nadia, orderId));
    }

    // Claimed at 2, so an agent who is not there is stuck from the moment the food is ready.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Marking_a_slow_order_ready_without_its_agent_there_puts_the_admins_name_on_it(
        bool someoneElseHasIt)
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
            Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        }
        else
        {
            await KitchenStartsPreparingAsync(orderId);
        }

        MoveClockTo(minute: 36);
        await omar.AssertOkAsync($"/api/orders/{orderId}/mark-ready");

        Assert.Equal((omarId, Omar), await HandlerOfAsync(nadia, orderId));
    }

    // The agent's 15 minutes are over at 17 and the kitchen is slow only from 31, so this step is what makes the order
    // stuck. It was not a step on a Stuck Order.
    [Fact]
    public async Task Marking_food_ready_that_was_not_late_puts_no_name_on_the_order()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (_, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        await KitchenStartsPreparingAsync(orderId);
        MoveClockTo(minute: 20);
        Assert.Null(await StuckRowAsync(omar, orderId));

        await omar.AssertOkAsync($"/api/orders/{orderId}/mark-ready");

        Assert.Equal((null, null), await HandlerOfAsync(omar, orderId));
        MoveClockTo(minute: 21);
        await AssertTakenAsync(nadia, orderId);
        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(omar, orderId));
    }

    [Fact]
    public async Task A_refused_action_puts_no_name_on_the_order()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var (orderId, _) = await ClaimedOrderAsync();
        await KitchenStartsPreparingAsync(orderId);
        MoveClockTo(minute: 35);

        using var refused = await nadia.PostAsync($"/api/orders/{orderId}/start-preparing", null);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task Handling_ends_15_minutes_after_the_last_step_and_another_step_starts_them_again()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        await nadia.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
        MoveClockTo(minute: 45);
        await nadia.AssertOkAsync($"/api/orders/{orderId}/release-agent");

        _factory.Clock.Set(At(60).AddTicks(-1));
        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        MoveClockTo(minute: 60);
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task The_kitchen_starting_a_slow_order_leaves_the_admins_name_on_it()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        await nadia.AssertOkAsync($"/api/orders/{orderId}/release-agent");

        MoveClockTo(minute: 36);
        await KitchenStartsPreparingAsync(orderId);

        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task Taking_a_free_stuck_order_puts_the_admins_name_on_it_and_is_recorded()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));

        using var response = await TakeAsync(nadia, orderId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var taken = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            (orderId, At(20)),
            (taken.GetProperty("orderId").GetInt32(), taken.GetProperty("takenAt").GetDateTime()));
        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        Assert.Equal(
            [new RecordRow(At(20), "Admin", nadiaId, "HandlingTaken", orderId, null, 1, null)],
            await nadia.ReadRecordAsync($"orderId={orderId}"));
    }

    [Fact]
    public async Task Taking_an_order_someone_else_is_handling_is_refused_with_their_name()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (_, omar) = await AdminAsync(Omar);
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        await AssertTakenAsync(nadia, orderId);

        using var refused = await TakeAsync(omar, orderId);

        await AssertAlreadyHandledByAsync(refused, Nadia);
        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(omar, orderId));
        Assert.Single(await omar.ReadRecordAsync($"orderId={orderId}"));
    }

    [Fact]
    public async Task Taking_over_from_the_admin_who_is_handling_it_is_recorded_with_who_it_was_taken_from()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        await AssertTakenAsync(nadia, orderId);

        MoveClockTo(minute: 21);
        await AssertTakenAsync(omar, orderId, takeOverFromId: nadiaId);

        Assert.Equal((omarId, Omar), await HandlerOfAsync(nadia, orderId));
        Assert.Equal(
            [
                new RecordRow(At(21), "Admin", omarId, "HandlingTakenOver", orderId, null, 1, nadiaId),
                new RecordRow(At(20), "Admin", nadiaId, "HandlingTaken", orderId, null, 1, null)
            ],
            await omar.ReadRecordAsync($"orderId={orderId}"));
    }

    [Fact]
    public async Task Taking_over_from_someone_who_no_longer_has_it_is_refused_with_the_current_name()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var (_, third) = await AdminAsync("Salma Fathy");
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        await AssertTakenAsync(nadia, orderId);
        await AssertTakenAsync(omar, orderId, takeOverFromId: nadiaId);

        using var refused = await TakeAsync(third, orderId, takeOverFromId: nadiaId);

        await AssertAlreadyHandledByAsync(refused, Omar);
        Assert.Equal((omarId, Omar), await HandlerOfAsync(third, orderId));
    }

    [Fact]
    public async Task Taking_over_from_someone_whose_handling_has_ended_is_an_ordinary_take()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        await AssertTakenAsync(nadia, orderId);

        MoveClockTo(minute: 35);
        await AssertTakenAsync(omar, orderId, takeOverFromId: nadiaId);

        Assert.Equal(
            new RecordRow(At(35), "Admin", omarId, "HandlingTaken", orderId, null, 1, null),
            (await omar.ReadRecordAsync($"orderId={orderId}"))[0]);
    }

    [Fact]
    public async Task Handling_ends_15_minutes_after_a_take_and_another_admin_can_then_take_the_order()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        await AssertTakenAsync(nadia, orderId);

        _factory.Clock.Set(At(35).AddTicks(-1));
        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(omar, orderId));
        using (var refused = await TakeAsync(omar, orderId))
        {
            await AssertAlreadyHandledByAsync(refused, Nadia);
        }

        MoveClockTo(minute: 35);
        Assert.Equal((null, null), await HandlerOfAsync(omar, orderId));
        await AssertTakenAsync(omar, orderId);
        Assert.Equal((omarId, Omar), await HandlerOfAsync(omar, orderId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_step_by_the_same_admin_starts_the_15_minutes_again(bool byActing)
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        await AssertTakenAsync(nadia, orderId);
        MoveClockTo(minute: 45);
        if (byActing)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/release-agent");
        }
        else
        {
            await AssertTakenAsync(nadia, orderId);
        }

        _factory.Clock.Set(At(60).AddTicks(-1));
        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        MoveClockTo(minute: 60);
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task An_order_can_be_taken_only_from_the_moment_it_is_stuck()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var orderId = await UnansweredOrderAsync();

        // The Acceptance Deadline is at 10.
        _factory.Clock.Set(At(10).AddTicks(-1));
        using (var refused = await TakeAsync(nadia, orderId))
        {
            await AssertRefusedAsync(refused, HttpStatusCode.Conflict, "OrderNotStuck");
        }

        Assert.Empty(await nadia.ReadRecordAsync($"orderId={orderId}"));
        MoveClockTo(minute: 10);
        await AssertTakenAsync(nadia, orderId);
    }

    [Fact]
    public async Task Taking_a_missing_order_is_not_found()
    {
        var (_, nadia) = await AdminAsync(Nadia);

        using var refused = await TakeAsync(nadia, orderId: 999_999);

        await AssertRefusedAsync(refused, HttpStatusCode.NotFound, "OrderNotFound");
    }

    [Theory]
    [InlineData("accept", null)]
    [InlineData("reject", "RestaurantBusy")]
    public async Task Answering_an_order_someone_else_is_handling_works_and_takes_it_off_the_list(
        string action, string? reasonCode)
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var (_, omar) = await AdminAsync(Omar);
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 10);
        await AssertTakenAsync(nadia, orderId);

        await omar.AssertOkAsync($"/api/orders/{orderId}/{action}", reasonCode is null ? null : new { reasonCode });

        Assert.Null(await StuckRowAsync(omar, orderId));
    }

    [Fact]
    public async Task Cancelling_an_order_someone_else_is_handling_works_and_takes_it_off_the_list()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var (_, omar) = await AdminAsync(Omar);
        var orderId = await AcceptedOrderAsync();
        MoveClockTo(minute: 35);
        await AssertTakenAsync(nadia, orderId);

        await omar.AssertOkAsync($"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested" });

        Assert.Null(await StuckRowAsync(omar, orderId));
    }

    [Fact]
    public async Task A_name_does_not_come_back_after_the_food_without_an_agent_is_marked_ready()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var (_, omar) = await AdminAsync(Omar);
        var orderId = await AcceptedOrderAsync();
        await KitchenStartsPreparingAsync(orderId);
        MoveClockTo(minute: 35);
        await AssertTakenAsync(nadia, orderId);

        MoveClockTo(minute: 36);
        await omar.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
        Assert.Null(await StuckRowAsync(omar, orderId));

        // No agent for 5 minutes, inside the 15 minutes of both steps.
        MoveClockTo(minute: 41);
        Assert.Equal((null, null), await HandlerOfAsync(omar, orderId));
    }

    [Fact]
    public async Task A_name_does_not_come_back_after_the_agent_of_ready_food_is_released()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var (_, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        await ReadyAsync(orderId);
        MoveClockTo(minute: 18);
        await AssertTakenAsync(nadia, orderId);

        MoveClockTo(minute: 19);
        await omar.AssertOkAsync($"/api/orders/{orderId}/release-agent");
        Assert.Null(await StuckRowAsync(omar, orderId));

        MoveClockTo(minute: 24);
        Assert.Equal((null, null), await HandlerOfAsync(omar, orderId));
    }

    [Fact]
    public async Task A_late_delivery_that_fails_keeps_the_admins_name()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (orderId, agentId) = await ClaimedOrderAsync();
        await ReadyAsync(orderId);
        MoveClockTo(minute: 6);
        await _factory.ArriveAsync(orderId, agentId);
        MoveClockTo(minute: 7);
        await _factory.PickUpAsync(orderId, agentId);
        MoveClockTo(minute: 53);
        await AssertTakenAsync(nadia, orderId);

        MoveClockTo(minute: 54);
        await _factory.FailAsync(orderId, agentId);

        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task A_name_is_dropped_when_the_order_was_not_stuck_in_between()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var orderId = await AcceptedOrderAsync();
        await ReadyAsync(orderId);
        MoveClockTo(minute: 11);
        await AssertTakenAsync(nadia, orderId);
        var agentId = await _factory.CreateAvailableAgentAsync();

        MoveClockTo(minute: 12);
        await _factory.ClaimAsync(orderId, agentId);
        Assert.Null(await StuckRowAsync(nadia, orderId));
        MoveClockTo(minute: 13);
        await _factory.ReleaseAsync(orderId, agentId);

        MoveClockTo(minute: 18);
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task A_name_is_dropped_when_food_that_was_not_picked_up_is_picked_up_and_fails_at_once()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var (orderId, agentId) = await ClaimedOrderAsync();
        await ReadyAsync(orderId);
        MoveClockTo(minute: 6);
        await _factory.ArriveAsync(orderId, agentId);
        MoveClockTo(minute: 17);
        await AssertTakenAsync(nadia, orderId);

        MoveClockTo(minute: 18);
        await _factory.PickUpAsync(orderId, agentId);
        MoveClockTo(minute: 19);
        await _factory.FailAsync(orderId, agentId);

        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task Taking_an_order_needs_admin_access()
    {
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);

        await _factory.AssertOnlyAdminsCanPostAsync($"/api/orders/{orderId}/handling", new { });
    }

    [Fact]
    public async Task An_unreadable_take_is_refused()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var orderId = await UnansweredOrderAsync();
        MoveClockTo(minute: 20);
        using var body = new StringContent("""{"takeOverFromId":"Nadia"}""", Encoding.UTF8, "application/json");

        using var refused = await nadia.PostAsync($"/api/orders/{orderId}/handling", body);

        await AssertRefusedAsync(refused, HttpStatusCode.BadRequest, "ValidationFailed");
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private static Task<HttpResponseMessage> TakeAsync(HttpClient admin, int orderId, int? takeOverFromId = null) =>
        admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/handling",
            takeOverFromId is null ? (object)new { } : new { takeOverFromId });

    private static async Task AssertTakenAsync(HttpClient admin, int orderId, int? takeOverFromId = null)
    {
        using var response = await TakeAsync(admin, orderId, takeOverFromId);
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<JsonElement> AssertRefusedAsync(
        HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
        return problem;
    }

    private static async Task AssertAlreadyHandledByAsync(HttpResponseMessage response, string fullName)
    {
        var problem = await AssertRefusedAsync(response, HttpStatusCode.Conflict, "OrderAlreadyHandled");
        Assert.Contains(fullName, problem.GetProperty("detail").GetString());
    }

    // Placed at 0 by restaurant 1: unanswered at its Acceptance Deadline, 10.
    private Task<int> UnansweredOrderAsync()
    {
        MoveClockTo(minute: 0);
        return _factory.PlaceOrderAsync();
    }

    // Ready at 5.
    private async Task ReadyAsync(int orderId)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        MoveClockTo(minute: 4);
        await KitchenStartsPreparingAsync(orderId);
        MoveClockTo(minute: 5);
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
    }

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private async Task<(int Id, HttpClient Client)> AdminAsync(string fullName)
    {
        var id = await _factory.CreateAdminAsync(fullName);
        return (id, _factory.CreateClientFor(id));
    }

    // Placed at 0 by restaurant 1 and accepted at 1: a slow kitchen from 31.
    private async Task<int> AcceptedOrderAsync()
    {
        MoveClockTo(minute: 0);
        var orderId = await _factory.PlaceOrderAsync();
        MoveClockTo(minute: 1);
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        return orderId;
    }

    // Then claimed at 2.
    private async Task<(int OrderId, int AgentId)> ClaimedOrderAsync()
    {
        var orderId = await AcceptedOrderAsync();
        var agentId = await _factory.CreateAvailableAgentAsync();
        MoveClockTo(minute: 2);
        await _factory.ClaimAsync(orderId, agentId);
        return (orderId, agentId);
    }

    private Task KitchenStartsPreparingAsync(int orderId) =>
        _factory.RunAsync<StartPreparingHandler, PreparingOrder>(
            handler => handler.Handle(new StartPreparingCommand(orderId, new FulfillmentActor.Restaurant(1))));

    /// <summary>The name on the order's row of the list of Stuck Orders, which it must have.</summary>
    private static async Task<(int? Id, string? FullName)> HandlerOfAsync(HttpClient admin, int orderId)
    {
        var row = await StuckRowAsync(admin, orderId);
        Assert.NotNull(row);
        var id = row.Value.GetProperty("handledById");
        return (
            id.ValueKind == JsonValueKind.Null ? null : id.GetInt32(),
            row.Value.GetProperty("handledByName").GetString());
    }

    private static async Task<JsonElement?> StuckRowAsync(HttpClient admin, int orderId)
    {
        for (var page = 1; ; page++)
        {
            var items = (await admin.GetJsonAsync($"/api/orders/stuck?page={page}&pageSize=50"))
                .GetProperty("items").EnumerateArray().ToList();
            if (items.Count == 0)
            {
                return null;
            }

            foreach (var row in items.Where(row => row.GetProperty("id").GetInt32() == orderId))
            {
                return row;
            }
        }
    }
}
