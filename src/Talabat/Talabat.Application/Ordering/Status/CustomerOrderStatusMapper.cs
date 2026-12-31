using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.Ordering.Status;

/// <summary>
/// The only place that turns an order's fulfillment and delivery into the
/// <see cref="CustomerOrderStatus"/> customers see (design D9).
/// </summary>
public static class CustomerOrderStatusMapper
{
    public static CustomerOrderProgress Map(OrderFulfillment fulfillment, Delivery? delivery)
    {
        ArgumentNullException.ThrowIfNull(fulfillment);

        var status = Find(fulfillment.Status, delivery?.Status)
            ?? throw new InvalidOperationException(
                $"Order {fulfillment.OrderId} has {Impossible(fulfillment.Status, delivery?.Status)}");

        return status switch
        {
            CustomerOrderStatus.Placed =>
                new CustomerOrderProgress(status, DeliveryAgentAssigned: false),
            CustomerOrderStatus.Rejected =>
                new CustomerOrderProgress(status, DeliveryAgentAssigned: false, ReasonCode: fulfillment.ReasonCode),
            CustomerOrderStatus.Cancelled =>
                new CustomerOrderProgress(
                    status,
                    DeliveryAgentAssigned: false,
                    CancelledBy: fulfillment.CancelledBy,
                    ReasonCode: fulfillment.ReasonCode),
            CustomerOrderStatus.DeliveryFailed =>
                new CustomerOrderProgress(
                    status, DeliveryAgentAssigned: true, ReasonCode: delivery!.FailureReasonCode),
            CustomerOrderStatus.OnTheWay or CustomerOrderStatus.Delivered =>
                new CustomerOrderProgress(status, DeliveryAgentAssigned: true),
            // Accepted, Preparing or ReadyForPickup: there is a delivery, which may still wait for an agent.
            _ => new CustomerOrderProgress(status, delivery!.AssignedAgentId is not null)
        };
    }

    /// <summary>The status alone, for a read that has the two stored statuses and no aggregates.</summary>
    /// <param name="delivery">Null when the order has no delivery.</param>
    public static CustomerOrderStatus StatusOf(OrderFulfillmentStatus fulfillment, DeliveryStatus? delivery) =>
        Find(fulfillment, delivery)
            ?? throw new InvalidOperationException($"An order has {Impossible(fulfillment, delivery)}");

    /// <summary>
    /// The grid read backwards: the stored statuses that give <paramref name="status"/>. Worked out from the grid, so
    /// the rule stays written once.
    /// </summary>
    public static CustomerOrderStages StagesOf(CustomerOrderStatus status)
    {
        var pairs = (
            from fulfillment in Enum.GetValues<OrderFulfillmentStatus>()
            from delivery in Enum.GetValues<DeliveryStatus>().Cast<DeliveryStatus?>().Prepend(null)
            where Find(fulfillment, delivery) == status
            select (fulfillment, delivery)).ToList();

        // Single, so that a grid with a second fulfillment status for one customer status fails here and not by
        // silently leaving orders out of a filtered list.
        return new CustomerOrderStages(
            pairs.Select(pair => pair.fulfillment).Distinct().Single(),
            pairs.Select(pair => pair.delivery).ToList());
    }

    // The grid. Null is a pair that no lifecycle allows.
    private static CustomerOrderStatus? Find(OrderFulfillmentStatus fulfillment, DeliveryStatus? delivery) =>
        (fulfillment, delivery) switch
        {
            (OrderFulfillmentStatus.AwaitingRestaurant, null) => CustomerOrderStatus.Placed,
            (OrderFulfillmentStatus.Rejected, null) => CustomerOrderStatus.Rejected,
            (OrderFulfillmentStatus.Cancelled, null or DeliveryStatus.Cancelled) => CustomerOrderStatus.Cancelled,
            (OrderFulfillmentStatus.Accepted, { } status) when IsBeforePickup(status) => CustomerOrderStatus.Accepted,
            (OrderFulfillmentStatus.Preparing, { } status) when IsBeforePickup(status) => CustomerOrderStatus.Preparing,
            (OrderFulfillmentStatus.ReadyForPickup, { } status) when IsBeforePickup(status) =>
                CustomerOrderStatus.ReadyForPickup,
            (OrderFulfillmentStatus.HandedOver, DeliveryStatus.PickedUp or DeliveryStatus.OutForDelivery) =>
                CustomerOrderStatus.OnTheWay,
            (OrderFulfillmentStatus.HandedOver, DeliveryStatus.Delivered) => CustomerOrderStatus.Delivered,
            (OrderFulfillmentStatus.HandedOver, DeliveryStatus.Failed) => CustomerOrderStatus.DeliveryFailed,
            _ => null
        };

    private static bool IsBeforePickup(DeliveryStatus delivery) =>
        delivery is DeliveryStatus.PendingAssignment
            or DeliveryStatus.Assigned
            or DeliveryStatus.ArrivedAtRestaurant;

    private static string Impossible(OrderFulfillmentStatus fulfillment, DeliveryStatus? delivery) =>
        $"fulfillment {fulfillment} with "
        + $"{(delivery is null ? "no delivery" : $"delivery {delivery}")}, which no lifecycle allows.";
}
