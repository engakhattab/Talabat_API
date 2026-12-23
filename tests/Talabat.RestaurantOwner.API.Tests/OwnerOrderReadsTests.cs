using System.Net;
using System.Text.Json;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.RestaurantOwner.API.Tests.Infrastructure;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// Spec 013 "Application" reads Active board, History and Order details; user stories 13–22; issue #73. Orders are
/// arranged through the real domain transitions (see <see cref="OrderArrangements"/>).
/// </summary>
public sealed class OwnerOrderReadsTests : IClassFixture<OwnerWebApplicationFactory>
{
    private static readonly DateTime Base = OwnerWebApplicationFactory.FixedUtcNow.AddHours(-3);

    private readonly OwnerWebApplicationFactory _factory;

    public OwnerOrderReadsTests(OwnerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // ---- Active board ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Active_board_lists_only_awaiting_accepted_preparing_and_ready_orders_oldest_first()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var ready = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.ReadyForPickup, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.HandedOver, productId, await _factory.CreateAgentAsync());
        var awaiting = await Place(restaurantId, customerId, Base.AddMinutes(3), OrderStage.AwaitingRestaurant, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(4), OrderStage.Rejected, productId);
        var preparing = await Place(restaurantId, customerId, Base.AddMinutes(5), OrderStage.Preparing, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(6), OrderStage.CancelledByCustomer, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(7), OrderStage.CancelledByRestaurant, productId);
        var accepted = await Place(restaurantId, customerId, Base.AddMinutes(8), OrderStage.Accepted, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, ActiveUrl(restaurantId));

        var entries = body.RootElement.EnumerateArray().ToArray();
        Assert.Equal([ready, awaiting, preparing, accepted], entries.Select(e => e.GetProperty("id").GetInt32()));
        Assert.Equal(
            ["ReadyForPickup", "AwaitingRestaurant", "Preparing", "Accepted"],
            entries.Select(e => e.GetProperty("fulfillmentStatus").GetString()));
    }

    [Fact]
    public async Task Active_board_of_an_owned_restaurant_without_orders_is_empty()
    {
        var (ownerId, restaurantId, _) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, ActiveUrl(restaurantId));

        Assert.Equal(JsonValueKind.Array, body.RootElement.ValueKind);
        Assert.Equal(0, body.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Board_entry_carries_the_lines_total_status_and_the_customer_first_name_only()
    {
        var (ownerId, restaurantId, _) = await ArrangeRestaurantAsync();
        var kofta = await _factory.CreateProductAsync(restaurantId, "Kofta plate", 85.50m);
        var salad = await _factory.CreateProductAsync(restaurantId, "Tahini salad", 20m);
        var customerId = await _factory.CreateCustomerAsync("Mona Ahmed Hassan");
        var placedAt = Base.AddMinutes(10);
        var orderId = await _factory.PlaceOrderAsync(
            restaurantId,
            customerId,
            placedAt,
            OrderStage.AwaitingRestaurant,
            [new OrderLine(kofta, "Kofta plate", 85.50m, 2), new OrderLine(salad, "Tahini salad", 20m, 3)]);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, ActiveUrl(restaurantId));

        var entry = Assert.Single(body.RootElement.EnumerateArray());
        Assert.Equal(orderId, entry.GetProperty("id").GetInt32());
        Assert.Equal(restaurantId, entry.GetProperty("restaurantId").GetInt32());
        AssertUtc(placedAt, entry.GetProperty("placedAt"));
        Assert.Equal(231m, entry.GetProperty("total").GetDecimal());
        Assert.Equal("AwaitingRestaurant", entry.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal("Mona", entry.GetProperty("customerFirstName").GetString());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("deliveryStatus").ValueKind);
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("deliveryAgentFirstName").ValueKind);
        var lines = entry.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, lines.Length);
        AssertLine(lines.Single(l => l.GetProperty("productId").GetInt32() == kofta), "Kofta plate", 2, 85.50m, 171m);
        AssertLine(lines.Single(l => l.GetProperty("productId").GetInt32() == salad), "Tahini salad", 3, 20m, 60m);
    }

    // The acceptance window is configurable, so the stored deadline is the only truth: 25 minutes here, not the default
    // 10, so a deadline calculated from placedAt would be wrong. It is returned in every active status.
    [Theory]
    [InlineData(OrderStage.AwaitingRestaurant)]
    [InlineData(OrderStage.Accepted)]
    [InlineData(OrderStage.Preparing)]
    [InlineData(OrderStage.ReadyForPickup)]
    public async Task Board_entry_carries_the_stored_acceptance_deadline_in_utc(OrderStage stage)
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var placedAt = Base.AddMinutes(10);
        await _factory.PlaceOrderAsync(
            restaurantId, customerId, placedAt, stage, [new OrderLine(productId, "Test dish", 40m, 1)],
            acceptanceWindow: TimeSpan.FromMinutes(25));
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, ActiveUrl(restaurantId));

        var entry = Assert.Single(body.RootElement.EnumerateArray());
        Assert.True(entry.TryGetProperty("acceptanceDeadline", out var deadline), "The entry has no acceptanceDeadline.");
        AssertUtc(Base.AddMinutes(35), deadline);
        AssertUtc(placedAt, entry.GetProperty("placedAt"));
    }

    [Fact]
    public async Task History_and_order_details_do_not_carry_the_acceptance_deadline()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var active = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.AwaitingRestaurant, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.Rejected, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var history = await GetJsonAsync(client, HistoryUrl(restaurantId));
        using var details = await GetJsonAsync(client, DetailsUrl(active));

        var finished = Assert.Single(history.RootElement.GetProperty("items").EnumerateArray());
        foreach (var order in new[] { finished, details.RootElement })
        {
            Assert.Equal(
                [
                    "id", "restaurantId", "placedAt", "items", "total", "fulfillmentStatus", "customerFirstName",
                    "deliveryStatus", "deliveryAgentFirstName", "cancelledBy", "reasonCode", "reasonNote"
                ],
                order.EnumerateObject().Select(member => member.Name));
        }
    }

    [Fact]
    public async Task Delivery_status_appears_after_acceptance_and_the_agent_first_name_after_a_claim()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var agentId = await _factory.CreateAgentAsync("Karim Mostafa Adel");
        var accepted = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.Accepted, productId);
        var claimed = await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.ReadyAndClaimed, productId, agentId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, ActiveUrl(restaurantId));

        var entries = body.RootElement.EnumerateArray().ToDictionary(e => e.GetProperty("id").GetInt32());
        Assert.Equal("PendingAssignment", entries[accepted].GetProperty("deliveryStatus").GetString());
        Assert.Equal(JsonValueKind.Null, entries[accepted].GetProperty("deliveryAgentFirstName").ValueKind);
        Assert.Equal("Assigned", entries[claimed].GetProperty("deliveryStatus").GetString());
        Assert.Equal("Karim", entries[claimed].GetProperty("deliveryAgentFirstName").GetString());
    }

    // A deleted account does not undo an order: the restaurant still has to cook and hand it over.
    [Fact]
    public async Task Order_stays_on_the_board_and_in_details_after_its_customer_and_agent_accounts_are_deleted()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync("Nour Deleted Customer");
        var agentId = await _factory.CreateAgentAsync("Ziad Deleted Agent");
        var orderId = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.ReadyAndClaimed, productId, agentId);
        await _factory.SoftDeleteUserAsync(customerId);
        await _factory.SoftDeleteUserAsync(agentId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var board = await GetJsonAsync(client, ActiveUrl(restaurantId));
        using var details = await GetJsonAsync(client, DetailsUrl(orderId));

        var entry = Assert.Single(board.RootElement.EnumerateArray());
        foreach (var order in new[] { entry, details.RootElement })
        {
            Assert.Equal(orderId, order.GetProperty("id").GetInt32());
            Assert.Equal("Nour", order.GetProperty("customerFirstName").GetString());
            Assert.Equal("Ziad", order.GetProperty("deliveryAgentFirstName").GetString());
        }
    }

    [Fact]
    public async Task A_soft_deleted_order_is_never_read()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var activeId = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.Accepted, productId);
        var finishedId = await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.Rejected, productId);
        await _factory.SoftDeleteOrderAsync(activeId);
        await _factory.SoftDeleteOrderAsync(finishedId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var board = await GetJsonAsync(client, ActiveUrl(restaurantId));
        using var history = await GetJsonAsync(client, HistoryUrl(restaurantId));
        using var details = await client.GetAsync(DetailsUrl(activeId));

        Assert.Equal(0, board.RootElement.GetArrayLength());
        Assert.Equal(0, history.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(0, history.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, details.StatusCode);
    }

    [Fact]
    public async Task Active_board_never_shows_another_restaurants_orders()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var mySecondRestaurant = await _factory.CreateRestaurantAsync(ownerId);
        var mySecondProduct = await _factory.CreateProductAsync(mySecondRestaurant, "Second dish", 10m);
        var (_, foreignRestaurant, foreignProduct) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var mine = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.AwaitingRestaurant, productId);
        await Place(mySecondRestaurant, customerId, Base.AddMinutes(2), OrderStage.AwaitingRestaurant, mySecondProduct);
        await Place(foreignRestaurant, customerId, Base.AddMinutes(3), OrderStage.AwaitingRestaurant, foreignProduct);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, ActiveUrl(restaurantId));

        Assert.Equal([mine], body.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task Active_board_of_a_foreign_or_missing_restaurant_is_the_same_not_found()
    {
        var (ownerId, _, _) = await ArrangeRestaurantAsync();
        var (_, foreignRestaurant, _) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        await AssertSameNotFoundAsync(
            client, ActiveUrl(foreignRestaurant), ActiveUrl(int.MaxValue), "RestaurantNotFound");
    }

    // ---- History -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task History_lists_only_handed_over_rejected_and_cancelled_orders_newest_first()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var handedOver = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.HandedOver, productId, await _factory.CreateAgentAsync());
        await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.AwaitingRestaurant, productId);
        var rejected = await Place(restaurantId, customerId, Base.AddMinutes(3), OrderStage.Rejected, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(4), OrderStage.Preparing, productId);
        var byCustomer = await Place(restaurantId, customerId, Base.AddMinutes(5), OrderStage.CancelledByCustomer, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(6), OrderStage.ReadyForPickup, productId);
        var byRestaurant = await Place(restaurantId, customerId, Base.AddMinutes(7), OrderStage.CancelledByRestaurant, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(8), OrderStage.Accepted, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, HistoryUrl(restaurantId));

        var root = body.RootElement;
        var entries = root.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([byRestaurant, byCustomer, rejected, handedOver], entries.Select(e => e.GetProperty("id").GetInt32()));
        Assert.Equal(
            ["Cancelled", "Cancelled", "Rejected", "HandedOver"],
            entries.Select(e => e.GetProperty("fulfillmentStatus").GetString()));
        Assert.Equal(4, root.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, root.GetProperty("page").GetInt32());
        Assert.Equal(20, root.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task History_pages_with_real_totals()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var oldest = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.Rejected, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.Rejected, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(3), OrderStage.Rejected, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(4), OrderStage.AwaitingRestaurant, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, HistoryUrl(restaurantId) + "?page=2&pageSize=2");

        var root = body.RootElement;
        Assert.Equal([oldest], root.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("id").GetInt32()));
        Assert.Equal(2, root.GetProperty("page").GetInt32());
        Assert.Equal(2, root.GetProperty("pageSize").GetInt32());
        Assert.Equal(3, root.GetProperty("totalCount").GetInt32());
    }

    [Theory]
    [InlineData("?page=0&pageSize=100", 1, 50)]
    [InlineData("?page=-3&pageSize=0", 1, 1)]
    public async Task History_paging_clamps_page_and_page_size(string query, int expectedPage, int expectedPageSize)
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.Rejected, productId);
        await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.Rejected, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, HistoryUrl(restaurantId) + query);

        var root = body.RootElement;
        Assert.Equal(expectedPage, root.GetProperty("page").GetInt32());
        Assert.Equal(expectedPageSize, root.GetProperty("pageSize").GetInt32());
        Assert.Equal(Math.Min(2, expectedPageSize), root.GetProperty("items").GetArrayLength());
        Assert.Equal(2, root.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Rejected_and_cancelled_history_entries_carry_cancelled_by_reason_code_and_note()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var rejected = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.Rejected, productId);
        var byCustomer = await Place(restaurantId, customerId, Base.AddMinutes(2), OrderStage.CancelledByCustomer, productId);
        var byRestaurant = await Place(restaurantId, customerId, Base.AddMinutes(3), OrderStage.CancelledByRestaurant, productId);
        var handedOver = await Place(restaurantId, customerId, Base.AddMinutes(4), OrderStage.HandedOver, productId, await _factory.CreateAgentAsync());
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, HistoryUrl(restaurantId));

        var entries = body.RootElement.GetProperty("items").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetInt32());
        // A rejection is the restaurant declining, not a cancellation: no canceller is recorded (lifecycle D2, D7).
        AssertEnding(entries[rejected], null, "ItemsUnavailable", OrderArrangements.RejectNote);
        AssertEnding(entries[byCustomer], "Customer", "OrderedByMistake", OrderArrangements.CustomerCancelNote);
        AssertEnding(entries[byRestaurant], "Restaurant", "KitchenIssue", OrderArrangements.RestaurantCancelNote);
        AssertEnding(entries[handedOver], null, null, null);
        Assert.Equal("Cancelled", entries[byRestaurant].GetProperty("deliveryStatus").GetString());
    }

    [Fact]
    public async Task History_of_a_foreign_or_missing_restaurant_is_the_same_not_found()
    {
        var (ownerId, _, _) = await ArrangeRestaurantAsync();
        var (_, foreignRestaurant, _) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        await AssertSameNotFoundAsync(
            client, HistoryUrl(foreignRestaurant), HistoryUrl(int.MaxValue), "RestaurantNotFound");
    }

    // ---- Order details -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Order_details_carry_every_field()
    {
        var (ownerId, restaurantId, _) = await ArrangeRestaurantAsync();
        var shawarma = await _factory.CreateProductAsync(restaurantId, "Shawarma wrap", 45m);
        var customerId = await _factory.CreateCustomerAsync("Omar Farouk");
        var agentId = await _factory.CreateAgentAsync("Youssef Ibrahim");
        var placedAt = Base.AddMinutes(20);
        var orderId = await _factory.PlaceOrderAsync(
            restaurantId, customerId, placedAt, OrderStage.HandedOver, [new OrderLine(shawarma, "Shawarma wrap", 45m, 4)], agentId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, DetailsUrl(orderId));

        var order = body.RootElement;
        Assert.Equal(orderId, order.GetProperty("id").GetInt32());
        Assert.Equal(restaurantId, order.GetProperty("restaurantId").GetInt32());
        AssertUtc(placedAt, order.GetProperty("placedAt"));
        Assert.Equal(180m, order.GetProperty("total").GetDecimal());
        Assert.Equal("HandedOver", order.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal("Omar", order.GetProperty("customerFirstName").GetString());
        Assert.Equal("PickedUp", order.GetProperty("deliveryStatus").GetString());
        Assert.Equal("Youssef", order.GetProperty("deliveryAgentFirstName").GetString());
        AssertLine(Assert.Single(order.GetProperty("items").EnumerateArray()), "Shawarma wrap", 4, 45m, 180m);
        Assert.Equal(shawarma, order.GetProperty("items")[0].GetProperty("productId").GetInt32());
        AssertEnding(order, null, null, null);
    }

    [Fact]
    public async Task Order_details_of_a_cancelled_order_carry_the_cancellation()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var orderId = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.CancelledByRestaurant, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, DetailsUrl(orderId));

        AssertEnding(body.RootElement, "Restaurant", "KitchenIssue", OrderArrangements.RestaurantCancelNote);
        Assert.Equal("Cancelled", body.RootElement.GetProperty("fulfillmentStatus").GetString());
    }

    [Fact]
    public async Task Order_details_of_any_owned_restaurant_are_found()
    {
        var (ownerId, _, _) = await ArrangeRestaurantAsync();
        var secondRestaurant = await _factory.CreateRestaurantAsync(ownerId);
        var secondProduct = await _factory.CreateProductAsync(secondRestaurant, "Second dish", 10m);
        var customerId = await _factory.CreateCustomerAsync();
        var orderId = await Place(secondRestaurant, customerId, Base.AddMinutes(1), OrderStage.Preparing, secondProduct);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, DetailsUrl(orderId));

        Assert.Equal(secondRestaurant, body.RootElement.GetProperty("restaurantId").GetInt32());
    }

    [Fact]
    public async Task Another_owners_order_and_a_missing_order_are_the_same_not_found()
    {
        var (ownerId, _, _) = await ArrangeRestaurantAsync();
        var (_, foreignRestaurant, foreignProduct) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var foreignOrder = await Place(foreignRestaurant, customerId, Base.AddMinutes(1), OrderStage.AwaitingRestaurant, foreignProduct);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        await AssertSameNotFoundAsync(client, DetailsUrl(foreignOrder), DetailsUrl(int.MaxValue), "OrderNotFound");
    }

    [Fact]
    public async Task An_order_of_an_unowned_restaurant_is_not_found()
    {
        var (ownerId, _, _) = await ArrangeRestaurantAsync();
        var unowned = await _factory.CreateRestaurantAsync(ownerId: null);
        var unownedProduct = await _factory.CreateProductAsync(unowned, "Unowned dish", 10m);
        var customerId = await _factory.CreateCustomerAsync();
        var orderId = await Place(unowned, customerId, Base.AddMinutes(1), OrderStage.AwaitingRestaurant, unownedProduct);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.GetAsync(DetailsUrl(orderId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- No personal data (Q7) ---------------------------------------------------------------------------------

    [Fact]
    public async Task No_read_returns_a_customer_or_agent_address_phone_email_or_full_name()
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerEmail = $"private-customer-{Guid.NewGuid():N}@test.com";
        var agentEmail = $"private-agent-{Guid.NewGuid():N}@test.com";
        var customerId = await _factory.CreatePersonAsync("Salma Nabil Fathy", customerEmail, "+201234567890");
        var agentId = await _factory.CreatePersonAsync("Hany Samir Lotfy", agentEmail, "+201098765432", asAgent: true);
        var secondAgentId = await _factory.CreateAgentAsync("Tarek Wael Said");
        var address = new DeliveryAddressSnapshot("99 Hidden Customer Street", "Heliopolis", "99B", "12");
        var active = await _factory.PlaceOrderAsync(
            restaurantId, customerId, Base.AddMinutes(1), OrderStage.ReadyAndClaimed,
            [new OrderLine(productId, "Test dish", 40m, 1)], agentId, address);
        var finished = await _factory.PlaceOrderAsync(
            restaurantId, customerId, Base.AddMinutes(2), OrderStage.HandedOver,
            [new OrderLine(productId, "Test dish", 40m, 1)], secondAgentId, address);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        foreach (var url in new[] { ActiveUrl(restaurantId), HistoryUrl(restaurantId), DetailsUrl(active), DetailsUrl(finished) })
        {
            using var response = await client.GetAsync(url);
            var json = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            foreach (var secret in new[]
                     {
                         customerEmail, agentEmail, "+201234567890", "+201098765432", "Salma Nabil", "Hany Samir",
                         "Tarek Wael", "Nabil", "Fathy", "Samir", "Lotfy", "Hidden Customer Street", "Heliopolis", "99B"
                     })
            {
                Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);
            }

            using var document = JsonDocument.Parse(json);
            AssertNoPersonalDataMembers(document.RootElement, url);
        }
    }

    // ---- Access (the order routes sit behind the same owner policy) ---------------------------------------------

    [Theory]
    [InlineData("/api/owner/restaurants/1/orders/active")]
    [InlineData("/api/owner/restaurants/1/orders/history")]
    [InlineData("/api/owner/orders/1")]
    public async Task Order_routes_refuse_a_caller_without_a_token(string url)
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/owner/restaurants/{0}/orders/active")]
    [InlineData("/api/owner/restaurants/{0}/orders/history")]
    [InlineData("/api/owner/orders/{1}")]
    public async Task Order_routes_refuse_an_owner_whose_capability_was_revoked(string urlFormat)
    {
        var (ownerId, restaurantId, productId) = await ArrangeRestaurantAsync();
        var customerId = await _factory.CreateCustomerAsync();
        var orderId = await Place(restaurantId, customerId, Base.AddMinutes(1), OrderStage.AwaitingRestaurant, productId);
        await _factory.SetCapabilitiesAsync(ownerId, UserType.Customer);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.GetAsync(string.Format(urlFormat, restaurantId, orderId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static string ActiveUrl(int restaurantId) => $"/api/owner/restaurants/{restaurantId}/orders/active";

    private static string HistoryUrl(int restaurantId) => $"/api/owner/restaurants/{restaurantId}/orders/history";

    private static string DetailsUrl(int orderId) => $"/api/owner/orders/{orderId}";

    private async Task<(int OwnerId, int RestaurantId, int ProductId)> ArrangeRestaurantAsync()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId);
        var productId = await _factory.CreateProductAsync(restaurantId, "Test dish", 40m);
        return (ownerId, restaurantId, productId);
    }

    private Task<int> Place(int restaurantId, int customerId, DateTime placedAt, OrderStage stage, int productId, int? agentId = null) =>
        _factory.PlaceOrderAsync(restaurantId, customerId, placedAt, stage, productId, agentId);

    private static void AssertLine(JsonElement line, string name, int quantity, decimal unitPrice, decimal lineTotal)
    {
        Assert.Equal(name, line.GetProperty("name").GetString());
        Assert.Equal(quantity, line.GetProperty("quantity").GetInt32());
        Assert.Equal(unitPrice, line.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(lineTotal, line.GetProperty("lineTotal").GetDecimal());
    }

    private static void AssertUtc(DateTime expectedUtc, JsonElement value)
    {
        var text = value.GetString()!;
        Assert.EndsWith("Z", text);
        Assert.Equal(new DateTimeOffset(expectedUtc), value.GetDateTimeOffset());
    }

    private static void AssertEnding(JsonElement entry, string? cancelledBy, string? reasonCode, string? reasonNote)
    {
        AssertNullableString(cancelledBy, entry.GetProperty("cancelledBy"));
        AssertNullableString(reasonCode, entry.GetProperty("reasonCode"));
        AssertNullableString(reasonNote, entry.GetProperty("reasonNote"));
    }

    private static void AssertNullableString(string? expected, JsonElement actual)
    {
        if (expected is null)
        {
            Assert.Equal(JsonValueKind.Null, actual.ValueKind);
        }
        else
        {
            Assert.Equal(expected, actual.GetString());
        }
    }

    private static void AssertNoPersonalDataMembers(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var name = property.Name.ToLowerInvariant();
                Assert.False(
                    name.Contains("email") || name.Contains("phone") || name.Contains("address") ||
                    name.Contains("street") || name.Contains("fullname") || name is "customerid" or "agentid" or "assignedagentid",
                    $"{path} exposes member '{property.Name}'.");
                AssertNoPersonalDataMembers(property.Value, $"{path}.{property.Name}");
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertNoPersonalDataMembers(item, $"{path}[]");
            }
        }
    }

    private static async Task AssertSameNotFoundAsync(HttpClient client, string foreignUrl, string missingUrl, string errorCode)
    {
        using var foreign = await client.GetAsync(foreignUrl);
        using var missing = await client.GetAsync(missingUrl);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var foreignBody = JsonDocument.Parse(await foreign.Content.ReadAsStringAsync());
        using var missingBody = JsonDocument.Parse(await missing.Content.ReadAsStringAsync());
        Assert.Equal(errorCode, foreignBody.RootElement.GetProperty("errorCode").GetString());
        foreach (var member in new[] { "status", "title", "detail", "errorCode" })
        {
            Assert.Equal(
                missingBody.RootElement.GetProperty(member).ToString(),
                foreignBody.RootElement.GetProperty(member).ToString());
        }
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path}: {(int)response.StatusCode} {content}");
        return JsonDocument.Parse(content);
    }
}
