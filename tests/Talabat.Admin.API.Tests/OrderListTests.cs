using System.Net;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;

namespace Talabat.Admin.API.Tests;

/// <summary>P8-T3, spec 014 "Orders": the Admin's list of orders, read over <c>GET /api/orders</c>.</summary>
public sealed class OrderListTests : IClassFixture<EveryStage>
{
    private static readonly string[] NewestFirst =
    [
        "CancelledAfterAccept", "CancelledEarly", "Rejected", "Failed", "Delivered", "OutForDelivery", "PickedUp",
        "ReadyArrived", "ReadyClaimed", "ReadyWaiting", "PreparingArrived", "PreparingClaimed", "PreparingWaiting",
        "AcceptedArrived", "AcceptedClaimed", "AcceptedWaiting", "Placed"
    ];

    private readonly EveryStage _stages;

    public OrderListTests(EveryStage stages)
    {
        _stages = stages;
    }

    [Fact]
    public async Task Every_order_is_listed_newest_first_and_of_two_placed_at_once_the_later_id_first()
    {
        var page = await ListAsync("pageSize=50");

        Assert.Equal(NewestFirst, Names(page));
        Assert.Equal(17, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(50, page.GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("Placed", "Placed", "Nile Pizza")]
    [InlineData("PreparingWaiting", "Preparing", "Cairo Grill")]
    [InlineData("ReadyClaimed", "ReadyForPickup", "Nile Pizza")]
    [InlineData("Delivered", "Delivered", "Nile Pizza")]
    [InlineData("CancelledAfterAccept", "Cancelled", "Cairo Grill")]
    public async Task A_row_shows_the_order_and_who_it_is_between(string name, string status, string restaurantName)
    {
        var order = _stages.Orders[name];

        var row = (await ListAsync("pageSize=50")).GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == order.Id);

        Assert.Equal(
            (order.PlacedAt, status, 50m, order.RestaurantId, restaurantName,
                _stages.Factory.NonAdminUserId, "Customer User", order.AgentId, order.AgentName),
            (row.GetProperty("placedAt").GetDateTime(),
                row.GetProperty("status").GetString(),
                row.GetProperty("total").GetDecimal(),
                row.GetProperty("restaurantId").GetInt32(),
                row.GetProperty("restaurantName").GetString(),
                row.GetProperty("customerId").GetInt32(),
                row.GetProperty("customerName").GetString(),
                row.GetProperty("agentId") is { ValueKind: JsonValueKind.Number } agent ? agent.GetInt32() : (int?)null,
                row.GetProperty("agentName").GetString()));
        Assert.Equal(
            ["agentId", "agentName", "customerId", "customerName", "id", "placedAt", "restaurantId",
                "restaurantName", "status", "total"],
            row.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Placed", new[] { "Placed" })]
    [InlineData("Accepted", new[] { "AcceptedArrived", "AcceptedClaimed", "AcceptedWaiting" })]
    [InlineData("Preparing", new[] { "PreparingArrived", "PreparingClaimed", "PreparingWaiting" })]
    [InlineData("ReadyForPickup", new[] { "ReadyArrived", "ReadyClaimed", "ReadyWaiting" })]
    [InlineData("OnTheWay", new[] { "OutForDelivery", "PickedUp" })]
    [InlineData("Delivered", new[] { "Delivered" })]
    [InlineData("Rejected", new[] { "Rejected" })]
    [InlineData("Cancelled", new[] { "CancelledAfterAccept", "CancelledEarly" })]
    [InlineData("DeliveryFailed", new[] { "Failed" })]
    public async Task A_status_lists_exactly_the_orders_in_it(string status, string[] expected)
    {
        var page = await ListAsync($"status={status}&pageSize=50");

        Assert.Equal(expected, Names(page));
        Assert.Equal(expected.Length, page.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Every_row_has_the_status_the_customer_is_told()
    {
        var page = await ListAsync("pageSize=50");

        foreach (var row in page.GetProperty("items").EnumerateArray())
        {
            var orderId = row.GetProperty("id").GetInt32();
            Assert.Equal(
                await _stages.Factory.CustomerStatusAsync(_stages.Factory.NonAdminUserId, orderId),
                row.GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task The_list_is_paged_with_the_real_total_and_a_clamped_page()
    {
        var second = await ListAsync("page=2&pageSize=5");
        var clamped = await ListAsync("page=0&pageSize=500");
        var smallest = await ListAsync("pageSize=0");

        Assert.Equal(NewestFirst[5..10], Names(second));
        Assert.Equal((2, 5, 17), Paging(second));
        Assert.Equal((1, 50, 17), Paging(clamped));
        Assert.Equal((1, 1, 17), Paging(smallest));
    }

    [Fact]
    public async Task Listing_orders_needs_admin_access()
    {
        using var anonymous = _stages.Factory.CreateClient();
        using var wrongScope = _stages.Factory.CreateClientFor(_stages.AdminId, "Admin", "delivery.api");
        using var wrongRole = _stages.Factory.CreateClientFor(_stages.AdminId, "Customer");
        using var revoked = _stages.Factory.CreateClientFor(_stages.Factory.NonAdminUserId, "Admin");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongScope.GetAsync("/api/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongRole.GetAsync("/api/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await revoked.GetAsync("/api/orders")).StatusCode);
    }

    private async Task<JsonElement> ListAsync(string query)
    {
        using var admin = _stages.Factory.CreateClientFor(_stages.AdminId);
        return await admin.GetJsonAsync($"/api/orders?{query}");
    }

    private IEnumerable<string> Names(JsonElement page) =>
        page.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetInt32())
            .Select(id => _stages.Orders.Single(order => order.Value.Id == id).Key)
            .ToList();

    private static (int, int, int) Paging(JsonElement page) =>
        (page.GetProperty("page").GetInt32(),
            page.GetProperty("pageSize").GetInt32(),
            page.GetProperty("totalCount").GetInt32());
}
