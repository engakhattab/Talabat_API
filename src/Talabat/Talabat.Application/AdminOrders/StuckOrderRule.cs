using Talabat.Domain.DomainServices.StuckOrders;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.AdminOrders;

/// <summary>
/// The one place that says which orders are Stuck Orders (spec 014). Written as LINQ over <see cref="IQueryable{T}"/>,
/// so a read side filters, counts and pages with it in the database, and a test runs it in memory.
/// </summary>
public sealed class StuckOrderRule
{
    private readonly StuckOrderLimits _limits;

    public StuckOrderRule(StuckOrderLimits limits)
    {
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
    }

    /// <summary>
    /// The stuck ones among <paramref name="orders"/>. An order is stuck from the moment its limit ends, that moment
    /// included.
    /// </summary>
    public IQueryable<StuckOrder> Among(IQueryable<StuckOrderFacts> orders, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(orders);

        var kitchenSlow = Seconds(_limits.KitchenSlow);
        var noAgent = Seconds(_limits.NoAgent);
        var agentNotArrived = Seconds(_limits.AgentNotArrived);
        var foodNotPickedUp = Seconds(_limits.FoodNotPickedUp);
        var dropOffLate = Seconds(_limits.DropOffLate);

        return orders
            // Which problem the order's state can have. Each needs another state, so there is at most one.
            .Select(order => new
            {
                Facts = order,
                Problem =
                    order.Fulfillment == OrderFulfillmentStatus.AwaitingRestaurant
                        ? StuckOrderProblem.KitchenNotAnswering
                    : order.Fulfillment == OrderFulfillmentStatus.Accepted
                        || order.Fulfillment == OrderFulfillmentStatus.Preparing
                        ? StuckOrderProblem.KitchenSlow
                    : order.Fulfillment == OrderFulfillmentStatus.ReadyForPickup
                        && order.Delivery == DeliveryStatus.PendingAssignment
                        ? StuckOrderProblem.NoAgent
                    : order.Fulfillment == OrderFulfillmentStatus.ReadyForPickup
                        && order.Delivery == DeliveryStatus.Assigned
                        ? StuckOrderProblem.AgentNotArrived
                    : order.Fulfillment == OrderFulfillmentStatus.ReadyForPickup
                        && order.Delivery == DeliveryStatus.ArrivedAtRestaurant
                        ? StuckOrderProblem.FoodNotPickedUp
                    : order.Delivery == DeliveryStatus.PickedUp || order.Delivery == DeliveryStatus.OutForDelivery
                        ? StuckOrderProblem.DropOffLate
                    : order.Delivery == DeliveryStatus.Failed
                        ? StuckOrderProblem.DeliveryFailed
                    : (StuckOrderProblem?)null
            })
            .Where(order => order.Problem != null)
            // When it became, or will become, stuck: the time the problem is counted from plus its limit.
            .Select(order => new StuckOrder
            {
                OrderId = order.Facts.OrderId,
                Problem = order.Problem!.Value,
                BeganAt =
                    order.Problem == StuckOrderProblem.KitchenNotAnswering
                        ? order.Facts.AcceptanceDeadline
                    : order.Problem == StuckOrderProblem.KitchenSlow
                        ? order.Facts.AcceptedAt!.Value.AddSeconds(kitchenSlow)
                    : order.Problem == StuckOrderProblem.NoAgent
                        ? (order.Facts.LastReleasedAt > order.Facts.ReadyAt
                            ? order.Facts.LastReleasedAt
                            : order.Facts.ReadyAt)!.Value.AddSeconds(noAgent)
                    : order.Problem == StuckOrderProblem.AgentNotArrived
                        ? order.Facts.AssignedAt!.Value.AddSeconds(agentNotArrived)
                    : order.Problem == StuckOrderProblem.FoodNotPickedUp
                        ? (order.Facts.ArrivedAtRestaurantAt > order.Facts.ReadyAt
                            ? order.Facts.ArrivedAtRestaurantAt
                            : order.Facts.ReadyAt)!.Value.AddSeconds(foodNotPickedUp)
                    : order.Problem == StuckOrderProblem.DropOffLate
                        ? order.Facts.PickedUpAt!.Value.AddSeconds(dropOffLate)
                    : order.Facts.FailedAt!.Value
            })
            .Where(order => order.BeganAt <= now);
    }

    // SQL Server's DATEADD takes a whole number, and EF Core casts what AddSeconds is given to int. So the rule adds
    // whole seconds itself, or the database and a test in memory would disagree. Rounded up, so no limit becomes zero.
    private static double Seconds(TimeSpan limit) => Math.Ceiling(limit.TotalSeconds);
}
