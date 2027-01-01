using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>P8-T3, spec 014 "Orders": one order with both timelines, read over <c>GET /api/orders/{orderId}</c>.</summary>
public sealed class OrderDetailsTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public OrderDetailsTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Fact]
    public async Task An_order_not_yet_accepted_shows_what_was_ordered_by_whom_and_the_deadline()
    {
        var customerId = await _factory.CreateCustomerAsync("Salma Adel Fouad", "+201000000111", "salma@test.com");
        var orderId = await _factory.PlaceOrderForAsync(
            customerId,
            (102, "Chicken Shawarma", 95m, 2),
            (101, "Mixed Grill Plate", 185m, 1));

        var order = await GetOrderAsync(orderId);

        AssertJson(
            new
            {
                id = orderId,
                placedAt = At(0),
                status = "Placed",
                total = 375m,
                lines = new[]
                {
                    new { productId = 101, name = "Mixed Grill Plate", quantity = 1, unitPrice = 185m, lineTotal = 185m },
                    new { productId = 102, name = "Chicken Shawarma", quantity = 2, unitPrice = 95m, lineTotal = 190m }
                },
                customer = new { id = customerId, fullName = "Salma Adel Fouad", phoneNumber = "+201000000111", email = "salma@test.com" },
                restaurant = new { id = 1, name = "Cairo Grill", kitchenPhoneNumber = (string?)null },
                agent = (object?)null,
                deliveryAddress = new { street = "9 Nile Street", city = "Giza", buildingNumber = "12B", floor = "3" },
                fulfillment = Fulfillment("AwaitingRestaurant", placedAt: 0),
                delivery = (object?)null,
                cancelledBy = (string?)null,
                reasonCode = (string?)null,
                reasonNote = (string?)null,
                resolution = (object?)null,
                recordEntries = Array.Empty<object>()
            },
            order);
    }

    [Fact]
    public async Task An_order_on_the_way_shows_both_timelines_and_the_agents_contacts()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync("Omar Sayed");
        var agentEmail = await _factory.SetPhoneNumberAsync(agentId, "+201000000222");
        var orderId = await ToPickupAsync(admin, agentId);
        MoveClockTo(minute: 7);
        await _factory.GoOutForDeliveryAsync(orderId, agentId);

        var order = await GetOrderAsync(orderId);

        Assert.Equal("OnTheWay", order.GetProperty("status").GetString());
        AssertJson(
            new { id = agentId, fullName = "Omar Sayed", phoneNumber = "+201000000222", email = agentEmail },
            order.GetProperty("agent"));
        AssertJson(
            Fulfillment("HandedOver", placedAt: 0, acceptedAt: 1, preparingAt: 3, readyAt: 5, handedOverAt: 6),
            order.GetProperty("fulfillment"));
        AssertJson(
            Delivery(
                await _factory.DeliveryIdOfAsync(orderId), "OutForDelivery",
                assignedAt: 2, arrivedAt: 4, pickedUpAt: 6, outForDeliveryAt: 7),
            order.GetProperty("delivery"));
        AssertEnded(order, cancelledBy: null, reasonCode: null, reasonNote: null);

        // Every entry of this order, as the Record itself shows them.
        var record = await admin.GetJsonAsync($"/api/record?orderId={orderId}");
        Assert.Equal(4, order.GetProperty("recordEntries").GetArrayLength());
        AssertJson(record.GetProperty("items"), order.GetProperty("recordEntries"));
    }

    [Fact]
    public async Task A_delivered_order_shows_when_it_arrived_and_who_brought_it()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync("Dina Samir");
        var orderId = await ToPickupAsync(admin, agentId);
        MoveClockTo(minute: 7);
        await _factory.GoOutForDeliveryAsync(orderId, agentId);
        MoveClockTo(minute: 20);
        await _factory.DeliverAsync(orderId, agentId);

        var order = await GetOrderAsync(orderId);

        Assert.Equal("Delivered", order.GetProperty("status").GetString());
        Assert.Equal("Dina Samir", order.GetProperty("agent").GetProperty("fullName").GetString());
        AssertJson(
            Delivery(
                await _factory.DeliveryIdOfAsync(orderId), "Delivered",
                assignedAt: 2, arrivedAt: 4, pickedUpAt: 6, outForDeliveryAt: 7, deliveredAt: 20),
            order.GetProperty("delivery"));
    }

    [Fact]
    public async Task A_rejected_order_shows_the_reason_and_the_note()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        MoveClockTo(minute: 4);
        await admin.AssertOkAsync(
            $"/api/orders/{orderId}/reject", new { reasonCode = "ItemsUnavailable", note = "No more koshari" });

        var order = await GetOrderAsync(orderId);

        Assert.Equal("Rejected", order.GetProperty("status").GetString());
        AssertEnded(order, cancelledBy: null, "ItemsUnavailable", "No more koshari");
        AssertJson(Fulfillment("Rejected", placedAt: 0, rejectedAt: 4), order.GetProperty("fulfillment"));
        Assert.Equal(JsonValueKind.Null, order.GetProperty("delivery").ValueKind);
        Assert.Equal(JsonValueKind.Null, order.GetProperty("agent").ValueKind);
    }

    [Fact]
    public async Task An_order_the_customer_cancelled_shows_that_and_their_reason()
    {
        var orderId = await _factory.PlaceOrderAsync();
        MoveClockTo(minute: 2);
        await _factory.CancelAsCustomerAsync(
            _factory.NonAdminUserId, orderId, FulfillmentReasonCode.ChangedMind, "Ordered twice");

        var order = await GetOrderAsync(orderId);

        Assert.Equal("Cancelled", order.GetProperty("status").GetString());
        AssertEnded(order, "Customer", "ChangedMind", "Ordered twice");
        AssertJson(Fulfillment("Cancelled", placedAt: 0, cancelledAt: 2), order.GetProperty("fulfillment"));
        Assert.Equal(JsonValueKind.Null, order.GetProperty("delivery").ValueKind);
    }

    [Fact]
    public async Task An_order_cancelled_after_a_claim_still_names_the_agent()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync("Hany Nabil");
        var orderId = await AcceptAndClaimAsync(admin, agentId);
        MoveClockTo(minute: 8);
        await admin.AssertOkAsync(
            $"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested", note = "Called support" });

        var order = await GetOrderAsync(orderId);

        Assert.Equal("Cancelled", order.GetProperty("status").GetString());
        AssertEnded(order, "Admin", "CustomerRequested", "Called support");
        AssertJson(Fulfillment("Cancelled", placedAt: 0, acceptedAt: 1, cancelledAt: 8), order.GetProperty("fulfillment"));
        AssertJson(
            Delivery(await _factory.DeliveryIdOfAsync(orderId), "Cancelled", assignedAt: 2, cancelledAt: 8),
            order.GetProperty("delivery"));
        Assert.Equal("Hany Nabil", order.GetProperty("agent").GetProperty("fullName").GetString());
    }

    [Fact]
    public async Task An_order_the_restaurant_cancelled_shows_that_and_its_reason()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        MoveClockTo(minute: 1);
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        MoveClockTo(minute: 9);
        await _factory.RunAsync<CancelFulfillmentHandler, CancelledFulfillment>(
            handler => handler.Handle(new CancelFulfillmentCommand(
                orderId, new FulfillmentActor.Restaurant(1), FulfillmentReasonCode.KitchenIssue, "The oven broke")));

        var order = await GetOrderAsync(orderId);

        Assert.Equal("Cancelled", order.GetProperty("status").GetString());
        AssertEnded(order, "Restaurant", "KitchenIssue", "The oven broke");
        AssertJson(Fulfillment("Cancelled", placedAt: 0, acceptedAt: 1, cancelledAt: 9), order.GetProperty("fulfillment"));
    }

    [Fact]
    public async Task A_failed_delivery_shows_the_agents_reason_and_note()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();
        var orderId = await ToPickupAsync(admin, agentId);
        MoveClockTo(minute: 30);
        await _factory.FailAsync(orderId, agentId, FulfillmentReasonCode.WrongAddress, "No such building");

        var order = await GetOrderAsync(orderId);

        Assert.Equal("DeliveryFailed", order.GetProperty("status").GetString());
        AssertEnded(order, cancelledBy: null, "WrongAddress", "No such building");
        AssertJson(
            Delivery(
                await _factory.DeliveryIdOfAsync(orderId), "Failed",
                assignedAt: 2, arrivedAt: 4, pickedUpAt: 6, failedAt: 30),
            order.GetProperty("delivery"));
    }

    [Fact]
    public async Task A_released_delivery_has_no_claim_times_and_the_record_shows_the_claim_and_the_release()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync("Karim Released");
        var orderId = await AcceptAndClaimAsync(admin, agentId);
        MoveClockTo(minute: 3);
        await _factory.ArriveAsync(orderId, agentId);
        MoveClockTo(minute: 4);
        await _factory.ReleaseAsync(orderId, agentId);

        var order = await GetOrderAsync(orderId);

        AssertJson(
            Delivery(await _factory.DeliveryIdOfAsync(orderId), "PendingAssignment"),
            order.GetProperty("delivery"));
        Assert.Equal(JsonValueKind.Null, order.GetProperty("agent").ValueKind);
        Assert.Equal(
            [
                ("DeliveryReleased", At(4), "Karim Released"),
                ("DeliveryClaimed", At(2), "Karim Released"),
                ("OrderAccepted", At(1), "Admin User")
            ],
            order.GetProperty("recordEntries").EnumerateArray().Select(entry => (
                entry.GetProperty("action").GetString()!,
                entry.GetProperty("occurredAt").GetDateTime(),
                entry.GetProperty("actorName").GetString()!)));
    }

    /// <summary>The only test that touches restaurant 2, because it changes its owner.</summary>
    [Fact]
    public async Task The_kitchens_number_is_the_current_owners_and_is_missing_without_an_owner_or_a_number()
    {
        var orderId = await _factory.PlaceOrderAsync(restaurantId: 2);
        var silent = await _factory.CreateCustomerAsync("Owner Without Number");
        var reachable = await _factory.CreateCustomerAsync("Owner With Number", "+201000000333");

        Assert.Null(await KitchenNumberAsync(orderId));

        await AssignOwnerAsync(restaurantId: 2, silent);
        Assert.Null(await KitchenNumberAsync(orderId));

        await AssignOwnerAsync(restaurantId: 2, reachable);
        Assert.Equal("+201000000333", await KitchenNumberAsync(orderId));
    }

    [Theory]
    [InlineData(999999)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task An_unknown_order_is_not_found(int orderId)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);

        using var response = await admin.GetAsync($"/api/orders/{orderId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("OrderNotFound", problem.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Reading_an_order_needs_admin_access()
    {
        var url = $"/api/orders/{await _factory.PlaceOrderAsync()}";
        await _factory.AssertOnlyAdminsCanGetAsync(url);
    }

    private static object Fulfillment(
        string status,
        int placedAt,
        int? acceptedAt = null,
        int? preparingAt = null,
        int? readyAt = null,
        int? handedOverAt = null,
        int? rejectedAt = null,
        int? cancelledAt = null) =>
        new
        {
            status,
            placedAt = At(placedAt),
            acceptanceDeadline = At(placedAt + 10),
            acceptedAt = AtOrNull(acceptedAt),
            preparingAt = AtOrNull(preparingAt),
            readyAt = AtOrNull(readyAt),
            handedOverAt = AtOrNull(handedOverAt),
            rejectedAt = AtOrNull(rejectedAt),
            cancelledAt = AtOrNull(cancelledAt)
        };

    private static object Delivery(
        int id,
        string status,
        int? assignedAt = null,
        int? arrivedAt = null,
        int? pickedUpAt = null,
        int? outForDeliveryAt = null,
        int? deliveredAt = null,
        int? cancelledAt = null,
        int? failedAt = null) =>
        new
        {
            id,
            status,
            assignedAt = AtOrNull(assignedAt),
            arrivedAtRestaurantAt = AtOrNull(arrivedAt),
            pickedUpAt = AtOrNull(pickedUpAt),
            outForDeliveryAt = AtOrNull(outForDeliveryAt),
            deliveredAt = AtOrNull(deliveredAt),
            cancelledAt = AtOrNull(cancelledAt),
            failedAt = AtOrNull(failedAt)
        };

    private static void AssertJson(object expected, JsonElement actual)
    {
        var expectedNode = JsonSerializer.SerializeToNode(expected, JsonSerializerOptions.Web);
        var actualNode = JsonNode.Parse(actual.GetRawText());
        Assert.True(
            JsonNode.DeepEquals(expectedNode, actualNode),
            $"Expected: {expectedNode!.ToJsonString()}{Environment.NewLine}Actual:   {actualNode!.ToJsonString()}");
    }

    private static void AssertEnded(JsonElement order, string? cancelledBy, string? reasonCode, string? reasonNote) =>
        Assert.Equal(
            (cancelledBy, reasonCode, reasonNote),
            (order.GetProperty("cancelledBy").GetString(),
                order.GetProperty("reasonCode").GetString(),
                order.GetProperty("reasonNote").GetString()));

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private static DateTime? AtOrNull(int? minute) => minute is { } value ? At(value) : null;

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private async Task<JsonElement> GetOrderAsync(int orderId)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        return await admin.GetJsonAsync($"/api/orders/{orderId}");
    }

    private async Task<string?> KitchenNumberAsync(int orderId) =>
        (await GetOrderAsync(orderId)).GetProperty("restaurant").GetProperty("kitchenPhoneNumber").GetString();

    private async Task AssignOwnerAsync(int restaurantId, int ownerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = await db.Restaurants.SingleAsync(item => item.Id == restaurantId);
        restaurant.AssignOwner(ownerId);
        await db.SaveChangesAsync();
    }

    // Placed at minute 0, accepted at 1, claimed at 2.
    private async Task<int> AcceptAndClaimAsync(HttpClient admin, int agentId)
    {
        var orderId = await _factory.PlaceOrderAsync();
        MoveClockTo(minute: 1);
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        MoveClockTo(minute: 2);
        await _factory.ClaimAsync(orderId, agentId);
        return orderId;
    }

    // Then preparing at 3, arrived at 4, ready at 5 and picked up at 6.
    private async Task<int> ToPickupAsync(HttpClient admin, int agentId)
    {
        var orderId = await AcceptAndClaimAsync(admin, agentId);
        MoveClockTo(minute: 3);
        await admin.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
        MoveClockTo(minute: 4);
        await _factory.ArriveAsync(orderId, agentId);
        MoveClockTo(minute: 5);
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
        MoveClockTo(minute: 6);
        await _factory.PickUpAsync(orderId, agentId);
        return orderId;
    }
}
