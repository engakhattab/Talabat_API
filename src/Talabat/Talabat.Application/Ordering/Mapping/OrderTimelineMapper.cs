using Talabat.Application.Ordering.Models;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.Ordering.Mapping;

/// <summary>
/// Reads an order's <see cref="OrderTimeline"/> from the times its fulfillment and delivery already store. Nothing new
/// is recorded: the kitchen stages come from <see cref="OrderFulfillment"/>, the road from <see cref="Delivery"/>.
/// </summary>
public static class OrderTimelineMapper
{
    public static OrderTimeline Map(OrderFulfillment fulfillment, Delivery? delivery)
    {
        ArgumentNullException.ThrowIfNull(fulfillment);

        return new OrderTimeline(
            AcceptedAt: fulfillment.AcceptedAt,
            PreparingAt: fulfillment.PreparingAt,
            ReadyAt: fulfillment.ReadyAt,
            // The customer status turns OnTheWay at pickup (CustomerOrderStatusMapper), so the stage starts there.
            OnTheWayAt: delivery?.PickedUpAt,
            DeliveredAt: delivery?.DeliveredAt,
            // At most one of these is set: a fulfillment ends rejected or cancelled before the Hand-over, a delivery
            // fails only after it.
            EndedAt: fulfillment.RejectedAt ?? fulfillment.CancelledAt ?? delivery?.FailedAt);
    }
}
