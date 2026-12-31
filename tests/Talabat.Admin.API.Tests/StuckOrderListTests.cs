using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T4a, spec 014 "Stuck Orders and Handling": the orders that need a person, read over <c>GET /api/orders/stuck</c>.
/// </summary>
public sealed class StuckOrderListTests : IClassFixture<EveryStage>
{
    // EveryStage happens between 10:00 and 12:00 on this day, so a day later every limit has ended.
    private static readonly DateTime NextDay = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The stuck stages of <see cref="EveryStage"/>, the oldest problem first.</summary>
    private static readonly string[] OldestFirst =
    [
        "Placed", "ReadyWaiting", "AcceptedWaiting", "AcceptedClaimed", "AcceptedArrived", "PreparingWaiting",
        "ReadyClaimed", "ReadyArrived", "PreparingClaimed", "PreparingArrived", "Failed", "PickedUp", "OutForDelivery"
    ];

    private readonly EveryStage _stages;

    public StuckOrderListTests(EveryStage stages)
    {
        _stages = stages;
    }

    /// <summary>
    /// Each stage's problem, the time of its timeline it is counted from, and the spec's limit. The order has waited since
    /// that time too, except an unanswered one, which has waited since it was placed.
    /// </summary>
    public static TheoryData<string, string, string, string, int> Stuck() => new()
    {
        { "Placed", "KitchenNotAnswering", "fulfillment", "acceptanceDeadline", 0 },
        { "AcceptedWaiting", "KitchenSlow", "fulfillment", "acceptedAt", 30 },
        { "AcceptedClaimed", "KitchenSlow", "fulfillment", "acceptedAt", 30 },
        { "AcceptedArrived", "KitchenSlow", "fulfillment", "acceptedAt", 30 },
        { "PreparingWaiting", "KitchenSlow", "fulfillment", "acceptedAt", 30 },
        { "PreparingClaimed", "KitchenSlow", "fulfillment", "acceptedAt", 30 },
        { "PreparingArrived", "KitchenSlow", "fulfillment", "acceptedAt", 30 },
        { "ReadyWaiting", "NoAgent", "fulfillment", "readyAt", 5 },
        { "ReadyClaimed", "AgentNotArrived", "delivery", "assignedAt", 15 },
        { "ReadyArrived", "FoodNotPickedUp", "delivery", "arrivedAtRestaurantAt", 10 },
        { "PickedUp", "DropOffLate", "delivery", "pickedUpAt", 45 },
        { "OutForDelivery", "DropOffLate", "delivery", "pickedUpAt", 45 },
        { "Failed", "DeliveryFailed", "delivery", "failedAt", 0 }
    };

    [Fact]
    public async Task The_stuck_orders_are_listed_oldest_problem_first_and_no_ended_order()
    {
        _stages.Factory.Clock.Set(NextDay);

        var page = await ListAsync("pageSize=50");

        Assert.Equal(OldestFirst, _stages.Names(page));
        Assert.Equal((1, 50, 13), page.Paging());
    }

    [Theory]
    [MemberData(nameof(Stuck))]
    public async Task An_order_is_listed_from_the_moment_its_limit_ends(
        string name, string problem, string timeline, string countedFrom, int limit)
    {
        var order = _stages.Orders[name];
        var countedAt = await TimeAsync(order.Id, timeline, countedFrom);
        var beganAt = countedAt.AddMinutes(limit);
        var waitingSince = name == "Placed" ? await TimeAsync(order.Id, "fulfillment", "placedAt") : countedAt;

        Assert.Null(await RowAtAsync(beganAt.AddTicks(-1), order.Id));

        foreach (var now in new[] { beganAt, beganAt.AddTicks(1) })
        {
            var row = await RowAtAsync(now, order.Id);

            Assert.NotNull(row);
            Assert.Equal(
                (problem, waitingSince, beganAt),
                (row.Value.GetProperty("problem").GetString(),
                    row.Value.GetProperty("waitingSince").GetDateTime(),
                    row.Value.GetProperty("problemBeganAt").GetDateTime()));
        }
    }

    [Fact]
    public async Task Of_orders_stuck_since_the_same_moment_the_lower_id_is_first()
    {
        _stages.Factory.Clock.Set(NextDay);

        var rows = (await ListAsync("pageSize=50")).GetProperty("items").EnumerateArray().ToList();

        // Accepted, claimed and arrived at different times, with limits that end at the same minute: 11:39.
        var tied = new[] { "PreparingWaiting", "ReadyClaimed", "ReadyArrived" }
            .Select(name => _stages.Orders[name].Id)
            .ToList();
        var listed = rows.Where(row => tied.Contains(row.GetProperty("id").GetInt32())).ToList();
        Assert.Single(listed.Select(row => row.GetProperty("problemBeganAt").GetDateTime()).Distinct());
        Assert.Equal(tied.Order(), listed.Select(row => row.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task A_row_is_the_orders_row_with_its_problem_and_its_two_times()
    {
        _stages.Factory.Clock.Set(NextDay);
        var id = _stages.Orders["ReadyClaimed"].Id;
        using var admin = _stages.Factory.CreateClientFor(_stages.AdminId);

        var row = Row(await ListAsync("pageSize=50"), id)!.Value;
        var ordersRow = Row(await admin.GetJsonAsync("/api/orders?pageSize=50"), id)!.Value;

        foreach (var property in ordersRow.EnumerateObject())
        {
            Assert.Equal(property.Value.GetRawText(), row.GetProperty(property.Name).GetRawText());
        }

        Assert.Equal(
            ["agentId", "agentName", "customerId", "customerName", "handledById", "handledByName", "id", "placedAt",
                "problem", "problemBeganAt", "restaurantId", "restaurantName", "status", "total", "waitingSince"],
            row.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        // Without the Z a browser would read the time as its own local one.
        Assert.EndsWith("Z", row.GetProperty("waitingSince").GetString());
        Assert.EndsWith("Z", row.GetProperty("problemBeganAt").GetString());
    }

    [Fact]
    public async Task The_stuck_list_is_paged_with_the_real_total_and_a_clamped_page()
    {
        _stages.Factory.Clock.Set(NextDay);

        var second = await ListAsync("page=2&pageSize=5");
        var clamped = await ListAsync("page=0&pageSize=500");
        var smallest = await ListAsync("pageSize=0");

        Assert.Equal(OldestFirst[5..10], _stages.Names(second));
        Assert.Equal((2, 5, 13), second.Paging());
        Assert.Equal((1, 50, 13), clamped.Paging());
        Assert.Equal((1, 1, 13), smallest.Paging());
    }

    [Fact]
    public async Task An_evening_with_nothing_late_gives_an_empty_list()
    {
        // 10:09: every order is placed, and the first limit ends at 10:10.
        _stages.Factory.Clock.Set(new DateTime(2026, 12, 30, 10, 9, 0, DateTimeKind.Utc));

        var page = await ListAsync("");

        Assert.Empty(_stages.Names(page));
        Assert.Equal((1, 20, 0), page.Paging());
    }

    [Fact]
    public async Task Listing_stuck_orders_needs_admin_access()
    {
        await _stages.Factory.AssertOnlyAdminsCanGetAsync("/api/orders/stuck");
    }

    [Fact]
    public async Task The_orders_list_filtered_to_stuck_has_exactly_the_stuck_orders_and_the_others_the_rest()
    {
        // 11:40: eight orders are stuck, and the rest are ended or still within their limit.
        _stages.Factory.Clock.Set(new DateTime(2026, 12, 30, 11, 40, 0, DateTimeKind.Utc));

        var stuck = await OrdersAsync("stuck=true&pageSize=50");
        var others = await OrdersAsync("stuck=false&pageSize=50");

        // Newest placed first, as the list always is.
        Assert.Equal(
            ["ReadyArrived", "ReadyClaimed", "ReadyWaiting", "PreparingWaiting", "AcceptedArrived", "AcceptedClaimed",
                "AcceptedWaiting", "Placed"],
            _stages.Names(stuck));
        Assert.Equal(
            ["CancelledAfterAccept", "CancelledEarly", "Rejected", "Failed", "Delivered", "OutForDelivery", "PickedUp",
                "PreparingArrived", "PreparingClaimed"],
            _stages.Names(others));
        Assert.Equal((1, 50, 8), stuck.Paging());
        Assert.Equal((1, 50, 9), others.Paging());
        Assert.Equal(
            _stages.Names(await ListAsync("pageSize=50")).Order(StringComparer.Ordinal),
            _stages.Names(stuck).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("stuck=true&status=Preparing", new[] { "PreparingWaiting" })]
    [InlineData("stuck=false&status=Preparing", new[] { "PreparingArrived", "PreparingClaimed" })]
    [InlineData("stuck=true&restaurantId=2", new[] { "ReadyClaimed", "Placed" })]
    [InlineData("stuck=false&restaurantId=2", new[] { "Rejected", "Delivered" })]
    [InlineData("stuck=true&agentId={releaser}", new[] { "AcceptedClaimed" })]
    [InlineData("stuck=false&agentId={releaser}", new string[0])]
    public async Task The_stuck_filter_combines_with_the_others(string filter, string[] expected)
    {
        _stages.Factory.Clock.Set(new DateTime(2026, 12, 30, 11, 40, 0, DateTimeKind.Utc));

        var page = await OrdersAsync(filter.Replace("{releaser}", _stages.ReleasingAgentId.ToString()));

        Assert.Equal(expected, _stages.Names(page));
        Assert.Equal(expected.Length, page.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task A_filtered_list_of_stuck_orders_is_paged_with_the_total_of_every_page()
    {
        _stages.Factory.Clock.Set(new DateTime(2026, 12, 30, 11, 40, 0, DateTimeKind.Utc));

        var second = await OrdersAsync("stuck=true&page=2&pageSize=3");

        Assert.Equal(["PreparingWaiting", "AcceptedArrived", "AcceptedClaimed"], _stages.Names(second));
        Assert.Equal((2, 3, 8), second.Paging());
    }

    [Fact]
    public async Task An_unreadable_stuck_filter_is_refused()
    {
        using var admin = _stages.Factory.CreateClientFor(_stages.AdminId);

        using var response = await admin.GetAsync("/api/orders?stuck=maybe");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ValidationFailed", problem.GetProperty("errorCode").GetString());
    }

    private async Task<JsonElement> OrdersAsync(string query)
    {
        using var admin = _stages.Factory.CreateClientFor(_stages.AdminId);
        return await admin.GetJsonAsync($"/api/orders?{query}");
    }

    private async Task<JsonElement> ListAsync(string query)
    {
        using var admin = _stages.Factory.CreateClientFor(_stages.AdminId);
        return await admin.GetJsonAsync($"/api/orders/stuck?{query}");
    }

    private async Task<JsonElement?> RowAtAsync(DateTime now, int orderId)
    {
        _stages.Factory.Clock.Set(now);
        return Row(await ListAsync("pageSize=50"), orderId);
    }

    private async Task<DateTime> TimeAsync(int orderId, string timeline, string property)
    {
        using var admin = _stages.Factory.CreateClientFor(_stages.AdminId);
        var details = await admin.GetJsonAsync($"/api/orders/{orderId}");
        return details.GetProperty(timeline).GetProperty(property).GetDateTime();
    }

    private static JsonElement? Row(JsonElement page, int orderId) =>
        page.GetProperty("items").EnumerateArray()
            .Where(row => row.GetProperty("id").GetInt32() == orderId)
            .Select(row => (JsonElement?)row)
            .SingleOrDefault();
}
