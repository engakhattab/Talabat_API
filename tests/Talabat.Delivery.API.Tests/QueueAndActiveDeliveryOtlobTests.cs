using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;
using DeliveryEntity = Talabat.Domain.Aggregates.DeliveryManagement.Delivery;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// Phase 6b ticket B2 (frontend spec 008, test catalogue 9 to 11; decision D20). The queue and the active delivery tell
/// the agent the cash to collect and the size of the order; ready food comes first in the queue; the customer's first
/// name appears only once the agent holds the delivery.
/// </summary>
public sealed class QueueAndActiveDeliveryOtlobTests : IClassFixture<CustomWebApplicationFactory>
{
    private const string PendingRoute = "/api/agent/deliveries/pending";
    private const string ActiveRoute = "/api/agent/deliveries/active";
    private const string SecretStreet = "7 Secret Lane";

    // 2 × 80 + 1 × 35: three dishes, 195 to collect.
    private static readonly CheckoutItemSnapshot[] TwoPlatesAndASandwich =
    [
        new(101, "Kofta plate", new Money(80m), 2),
        new(102, "Liver sandwich", new Money(35m), 1)
    ];

    private readonly CustomWebApplicationFactory _factory;

    public QueueAndActiveDeliveryOtlobTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // ── Test 9: total and number of dishes ─────────────────────────

    [Fact]
    public async Task Queue_entry_carries_the_stored_order_total_and_the_dishes_counted_by_quantity()
    {
        var orderId = await ArrangePendingDeliveryAsync(TwoPlatesAndASandwich, ready: false, DateTime.UtcNow);

        using var queue = await GetJsonAsync(AgentClient(_factory.DeliveryAgentUserId), PendingRoute);
        var entry = queue.RootElement.EnumerateArray()
            .Single(item => item.GetProperty("orderId").GetInt32() == orderId);

        Assert.Equal(195m, entry.GetProperty("orderTotal").GetDecimal());
        Assert.Equal(3, entry.GetProperty("dishCount").GetInt32());
    }

    [Fact]
    public async Task Active_delivery_carries_the_stored_order_total_and_the_dishes_counted_by_quantity()
    {
        await EnsureAgentBHoldsMonasDeliveryAsync();

        using var active = await GetJsonAsync(AgentClient(_factory.AgentBUserId), ActiveRoute);

        Assert.Equal(195m, active.RootElement.GetProperty("orderTotal").GetDecimal());
        Assert.Equal(3, active.RootElement.GetProperty("dishCount").GetInt32());
    }

    // ── Test 10: ready first, then the rest, each group oldest first (D20) ─────

    [Fact]
    public async Task Queue_lists_ready_orders_first_then_the_rest_each_group_oldest_first()
    {
        var now = DateTime.UtcNow;
        var oldestNotReady = await ArrangePendingDeliveryAsync(TwoPlatesAndASandwich, ready: false, now.AddMinutes(-30));
        var newerReady = await ArrangePendingDeliveryAsync(TwoPlatesAndASandwich, ready: true, now.AddMinutes(-10));
        var olderReady = await ArrangePendingDeliveryAsync(TwoPlatesAndASandwich, ready: true, now.AddMinutes(-20));
        var newestNotReady = await ArrangePendingDeliveryAsync(TwoPlatesAndASandwich, ready: false, now.AddMinutes(-5));
        // Preparing is one of "the rest": it sits by age between the two Accepted orders, so a sort that kept it apart
        // from Accepted (before or after them) fails.
        var preparing = await ArrangePendingDeliveryAsync(
            TwoPlatesAndASandwich, ready: false, now.AddMinutes(-15), preparing: true);

        using var queue = await GetJsonAsync(AgentClient(_factory.DeliveryAgentUserId), PendingRoute);
        var entries = queue.RootElement.EnumerateArray()
            .Select(item => (
                OrderId: item.GetProperty("orderId").GetInt32(),
                Ready: item.GetProperty("fulfillmentStatus").GetString() == nameof(OrderFulfillmentStatus.ReadyForPickup),
                CreatedAt: item.GetProperty("createdAt").GetDateTimeOffset()))
            .ToList();

        var arranged = new[] { oldestNotReady, newerReady, olderReady, newestNotReady, preparing };
        Assert.Equal(
            [olderReady, newerReady, oldestNotReady, preparing, newestNotReady],
            entries.Where(entry => arranged.Contains(entry.OrderId)).Select(entry => entry.OrderId));

        // The rule holds for the whole queue, not only for the arranged entries.
        var expected = entries
            .OrderBy(entry => entry.Ready ? 0 : 1)
            .ThenBy(entry => entry.CreatedAt)
            .Select(entry => entry.OrderId);
        Assert.Equal(expected, entries.Select(entry => entry.OrderId));
    }

    // ── Test 11: first name on the active delivery only; nothing personal in the queue ─────

    [Fact]
    public async Task Active_delivery_carries_the_customers_first_name_and_never_the_full_name()
    {
        // The fixture's active delivery belongs to "Test Customer".
        using var response = await AgentClient(_factory.DeliveryAgentUserId).GetAsync(ActiveRoute);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var active = JsonDocument.Parse(body);

        Assert.Equal("Test", active.RootElement.GetProperty("customerFirstName").GetString());
        Assert.DoesNotContain("Test Customer", body);
    }

    [Fact]
    public async Task Active_delivery_sends_a_one_word_name_whole()
    {
        await EnsureAgentBHoldsMonasDeliveryAsync();

        using var active = await GetJsonAsync(AgentClient(_factory.AgentBUserId), ActiveRoute);

        Assert.Equal("Mona", active.RootElement.GetProperty("customerFirstName").GetString());
    }

    [Fact]
    public async Task Queue_entry_carries_exactly_the_public_members_and_no_customer_name_address_or_phone()
    {
        var orderId = await ArrangePendingDeliveryAsync(TwoPlatesAndASandwich, ready: true, DateTime.UtcNow);

        using var response = await AgentClient(_factory.DeliveryAgentUserId).GetAsync(PendingRoute);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var queue = JsonDocument.Parse(body);
        var entry = queue.RootElement.EnumerateArray()
            .Single(item => item.GetProperty("orderId").GetInt32() == orderId);

        Assert.Equal(
            new[]
            {
                "createdAt", "dishCount", "fulfillmentStatus", "id", "orderId", "orderTotal", "pickupCity",
                "pickupStreet", "restaurantId", "restaurantName", "status"
            },
            entry.EnumerateObject().Select(member => member.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Test Customer", body);
        Assert.DoesNotContain("+201000000099", body);
        Assert.DoesNotContain(SecretStreet, body);
    }

    // ── Arrangements ───────────────────────────────────────────────

    private HttpClient AgentClient(int agentId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, agentId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "DeliveryAgent");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "delivery.api");
        return client;
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string route)
    {
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<int> AddCustomerAsync(string fullName)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var customer = User.Register($"otlob-{Guid.NewGuid():N}", $"otlob-{Guid.NewGuid():N}@test.com", fullName);
        db.Users.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    /// <summary>
    /// An accepted order (preparing when <paramref name="preparing"/>, ready for pickup when <paramref name="ready"/>)
    /// whose unassigned delivery entered the queue at <paramref name="queuedAt"/>. The order goes to the fixture's
    /// customer and to a private drop-off street.
    /// </summary>
    private async Task<int> ArrangePendingDeliveryAsync(
        IReadOnlyCollection<CheckoutItemSnapshot> lines,
        bool ready,
        DateTime queuedAt,
        bool preparing = false)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var customerId = await db.Orders.Select(order => order.CustomerId).FirstAsync();
        var (order, _) = await AddDeliveryAsync(db, customerId, lines, ready, queuedAt, preparing);
        return order.Id;
    }

    /// <summary>
    /// Agent B holds the delivery of an accepted order of two plates and a sandwich placed by "Mona". An agent holds
    /// one active delivery at most (a unique index), so the tests that read it share one arrangement.
    /// </summary>
    private async Task EnsureAgentBHoldsMonasDeliveryAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var agentId = _factory.AgentBUserId;
        if (await db.Deliveries.AnyAsync(delivery => delivery.AssignedAgentId == agentId))
        {
            return;
        }

        var customerId = await AddCustomerAsync("Mona");
        var now = DateTime.UtcNow;
        var (_, delivery) = await AddDeliveryAsync(db, customerId, TwoPlatesAndASandwich, ready: false, now);
        delivery.AssignAgent(agentId, now.AddSeconds(1));
        await db.SaveChangesAsync();
    }

    private static async Task<(Order Order, DeliveryEntity Delivery)> AddDeliveryAsync(
        TalabatDbContext db,
        int customerId,
        IReadOnlyCollection<CheckoutItemSnapshot> lines,
        bool ready,
        DateTime placedAt,
        bool preparing = false)
    {
        var dropOff = new DeliveryAddressSnapshot(SecretStreet, "Giza", "7", "3");
        var order = Order.CreateFromCheckout(customerId, 1, "Cairo Grill", lines, dropOff, placedAt);
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        var fulfillment = new OrderFulfillment(order.Id, order.RestaurantId, placedAt, TimeSpan.FromMinutes(10));
        fulfillment.Accept(order.RestaurantId, placedAt);
        if (preparing)
        {
            fulfillment.StartPreparing(order.RestaurantId, placedAt);
        }

        if (ready)
        {
            fulfillment.MarkReady(order.RestaurantId, placedAt);
        }

        db.OrderFulfillments.Add(fulfillment);

        var delivery = new DeliveryEntity(
            order.Id,
            customerId,
            order.RestaurantId,
            order.RestaurantName,
            new DeliveryAddressSnapshot("Tahrir Street", "Cairo", "1"),
            dropOff,
            placedAt);
        db.Deliveries.Add(delivery);
        await db.SaveChangesAsync();

        return (order, delivery);
    }
}
