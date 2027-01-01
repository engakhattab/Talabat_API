using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Domain.DomainServices.StuckOrders;

/// <summary>
/// The one place that says which orders are Stuck Orders (spec 014). A domain service, because it judges a fulfillment,
/// its delivery and the delivery's last Release together.
/// </summary>
public sealed class StuckOrderDomainService
{
    private readonly StuckOrderLimits _limits;

    public StuckOrderDomainService(StuckOrderLimits limits)
    {
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
    }

    /// <summary>
    /// The order's problem, or null when it has none. An order is stuck from the moment its limit ends, that moment
    /// included.
    /// </summary>
    public StuckOrder? Find(StuckOrderFacts order, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(order);

        // One arm for each row of the spec's table: the problem, when the step started, and when that is too long. A
        // time that is missing, which no lifecycle allows, gives no problem.
        (StuckOrderProblem Problem, DateTime? Since, DateTime? BeganAt)? found =
            (order.Fulfillment, order.Delivery) switch
            {
                (OrderFulfillmentStatus.AwaitingRestaurant, _) =>
                    (StuckOrderProblem.KitchenNotAnswering, order.PlacedAt, order.AcceptanceDeadline),
                (OrderFulfillmentStatus.Accepted or OrderFulfillmentStatus.Preparing, _) =>
                    After(StuckOrderProblem.KitchenSlow, order.AcceptedAt, _limits.KitchenSlow),
                (OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.PendingAssignment) =>
                    After(StuckOrderProblem.NoAgent, Later(order.LastReleasedAt, order.ReadyAt), _limits.NoAgent),
                // The limit runs from the claim, but nothing is wrong before there is food to collect.
                (OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned) =>
                    (StuckOrderProblem.AgentNotArrived,
                        order.AssignedAt,
                        Later(order.AssignedAt + _limits.AgentNotArrived, order.ReadyAt)),
                (OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant) =>
                    After(
                        StuckOrderProblem.FoodNotPickedUp,
                        Later(order.ArrivedAtRestaurantAt, order.ReadyAt),
                        _limits.FoodNotPickedUp),
                (_, DeliveryStatus.PickedUp or DeliveryStatus.OutForDelivery) =>
                    After(StuckOrderProblem.DropOffLate, order.PickedUpAt, _limits.DropOffLate),
                // A failure needs a person until a Resolution settles it.
                (_, DeliveryStatus.Failed) when order.ResolvedAt is null =>
                    (StuckOrderProblem.DeliveryFailed, order.FailedAt, order.FailedAt),
                _ => null
            };

        return found is (var problem, { } since, { } beganAt) && beganAt <= now
            ? new StuckOrder
            {
                OrderId = order.OrderId,
                Problem = problem,
                WaitingSince = since,
                BeganAt = beganAt,
                StuckSince = StuckSince(order, problem, beganAt)
            }
            : null;
    }

    // Two problems can begin at the very moment an older one ends, so the order was never unstuck in between. Every
    // other change of problem has a gap, because every limit is greater than zero.
    private DateTime StuckSince(StuckOrderFacts order, StuckOrderProblem problem, DateTime beganAt)
    {
        var olderBeganAt = problem switch
        {
            // Begins as the food becomes ready, when the claim is old enough by then.
            StuckOrderProblem.AgentNotArrived when beganAt == order.ReadyAt => order.AcceptedAt + _limits.KitchenSlow,
            StuckOrderProblem.DeliveryFailed => order.PickedUpAt + _limits.DropOffLate,
            _ => null
        };

        return olderBeganAt is { } older && older <= beganAt ? older : beganAt;
    }

    private static (StuckOrderProblem, DateTime?, DateTime?) After(
        StuckOrderProblem problem, DateTime? since, TimeSpan limit) =>
        (problem, since, since + limit);

    // The later of the two; a missing first one leaves the second.
    private static DateTime? Later(DateTime? first, DateTime? second) => first > second ? first : second;
}
