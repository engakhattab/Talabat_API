using Talabat.Application.DeliveryAgents.GetActiveDelivery;
using Talabat.Application.DeliveryAgents.GetPendingDeliveries;
using Talabat.Application.Tests.TestDoubles;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Tests.Domain.DeliveryAgents;

/// <summary>Delivery agents see the order fulfillment status before they try to pick up (design D5, BR-DEL-020).</summary>
public sealed class DeliveryFulfillmentStatusTests
{
    private static readonly DeliveryAddressSnapshot Address = new("Street", "City", "1", null);
    private static readonly DateTime Now = new(2026, 10, 30, 12, 0, 0, DateTimeKind.Utc);
    private const int RestaurantId = 1;
    private const int AgentId = 10;

    // Design §4 test 26.
    [Fact]
    public async Task Pending_and_active_deliveries_include_fulfillment_status()
    {
        var deliveries = new FakeDeliveryRepository();
        var fulfillments = new FakeOrderFulfillmentRepository();

        var acceptedOrder = AddOrder(deliveries, fulfillments, orderId: 301, deliveryId: 1);
        var preparingOrder = AddOrder(deliveries, fulfillments, orderId: 302, deliveryId: 2);
        preparingOrder.Fulfillment.StartPreparing(RestaurantId, Now);
        var readyOrder = AddOrder(deliveries, fulfillments, orderId: 303, deliveryId: 3);
        readyOrder.Fulfillment.MarkReady(RestaurantId, Now);
        var activeOrder = AddOrder(deliveries, fulfillments, orderId: 304, deliveryId: 4);
        activeOrder.Fulfillment.StartPreparing(RestaurantId, Now);
        activeOrder.Delivery.AssignAgent(AgentId, Now.AddMinutes(1));

        var pending = await new GetPendingDeliveriesHandler(deliveries, fulfillments, OrdersFor(301, 302, 303))
            .Handle(new GetPendingDeliveriesQuery(AgentId));
        var active = await new GetActiveDeliveryHandler(deliveries, CustomerRepository(), fulfillments, OrdersFor(304))
            .Handle(new GetActiveDeliveryQuery(AgentId));

        Assert.True(pending.IsSuccess);
        Assert.Equal(
            new[]
            {
                (301, OrderFulfillmentStatus.Accepted),
                (302, OrderFulfillmentStatus.Preparing),
                (303, OrderFulfillmentStatus.ReadyForPickup)
            },
            pending.Value!.Select(dto => (dto.OrderId, dto.FulfillmentStatus)).OrderBy(pair => pair.OrderId));

        Assert.True(active.IsSuccess);
        Assert.Equal(304, active.Value!.OrderId);
        Assert.Equal(OrderFulfillmentStatus.Preparing, active.Value.FulfillmentStatus);
    }

    // D3: a delivery is created only by acceptance, so one without a fulfillment is corrupt data, reported the same
    // descriptive way by every query that reads both.
    [Fact]
    public async Task Delivery_without_a_fulfillment_is_reported_as_a_broken_invariant()
    {
        var deliveries = new FakeDeliveryRepository();
        var orphan = new Delivery(399, 1, RestaurantId, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(orphan, 9);
        orphan.AssignAgent(AgentId, Now);
        var pendingOrphan = new Delivery(398, 1, RestaurantId, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(pendingOrphan, 8);
        deliveries.Deliveries.Add(orphan);
        deliveries.Deliveries.Add(pendingOrphan);
        var noFulfillments = new FakeOrderFulfillmentRepository();

        var pending = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GetPendingDeliveriesHandler(deliveries, noFulfillments, OrdersFor(398)).Handle(new GetPendingDeliveriesQuery(AgentId)));
        var active = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GetActiveDeliveryHandler(deliveries, CustomerRepository(), noFulfillments, OrdersFor(399))
                .Handle(new GetActiveDeliveryQuery(AgentId)));

        Assert.Contains("order 398", pending.Message);
        Assert.Contains("order 399", active.Message);
    }

    // Phase 6b B2: a delivery is created only from an order, so one whose order is missing is corrupt data too. The
    // queue and the active delivery read the stored total and dishes, and report the missing order by its id.
    [Fact]
    public async Task Delivery_without_its_order_is_reported_as_a_broken_invariant()
    {
        var deliveries = new FakeDeliveryRepository();
        var fulfillments = new FakeOrderFulfillmentRepository();
        AddOrder(deliveries, fulfillments, orderId: 398, deliveryId: 8);
        var active = AddOrder(deliveries, fulfillments, orderId: 399, deliveryId: 9);
        active.Delivery.AssignAgent(AgentId, Now.AddMinutes(1));
        var noOrders = new FakeOrderRepository();

        var pendingFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GetPendingDeliveriesHandler(deliveries, fulfillments, noOrders).Handle(new GetPendingDeliveriesQuery(AgentId)));
        var activeFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GetActiveDeliveryHandler(deliveries, CustomerRepository(), fulfillments, noOrders)
                .Handle(new GetActiveDeliveryQuery(AgentId)));

        Assert.Contains("has no order 398", pendingFailure.Message);
        Assert.Contains("has no order 399", activeFailure.Message);
    }

    private static (Delivery Delivery, OrderFulfillment Fulfillment) AddOrder(
        FakeDeliveryRepository deliveries,
        FakeOrderFulfillmentRepository fulfillments,
        int orderId,
        int deliveryId)
    {
        var fulfillment = new OrderFulfillment(orderId, RestaurantId, Now, TimeSpan.FromMinutes(10));
        fulfillment.Accept(RestaurantId, Now);
        fulfillments.Fulfillments.Add(fulfillment);

        var delivery = new Delivery(orderId, 1, RestaurantId, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(delivery, deliveryId);
        deliveries.Deliveries.Add(delivery);

        return (delivery, fulfillment);
    }

    /// <summary>The stored orders behind the deliveries (Phase 6b B2 reads their total and dishes).</summary>
    private static FakeOrderRepository OrdersFor(params int[] orderIds)
    {
        var orders = new FakeOrderRepository();
        orders.Orders.AddRange(orderIds.Select(orderId => TestData.CreateOrder(orderId)));
        return orders;
    }

    private static FakeUserRepository CustomerRepository()
    {
        var customer = User.Register("customer@test.com", "customer@test.com", "Customer");
        customer.SetPhoneNumber("+201000000099");
        TestIds.SetId(customer, 1);
        var users = new FakeUserRepository();
        users.Users.Add(customer);
        return users;
    }
}
