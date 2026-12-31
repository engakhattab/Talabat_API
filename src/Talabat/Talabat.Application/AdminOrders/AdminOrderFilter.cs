using Talabat.Application.Ordering.Status;

namespace Talabat.Application.AdminOrders;

/// <summary>
/// What to show of the orders; every value given narrows the list. <paramref name="AgentId"/> is the Delivery Agent who
/// holds, or finished with, the delivery now, so one who released it no longer matches. <paramref name="From"/> is
/// included and <paramref name="To"/> is not; both are the time the order was placed, in UTC.
/// <paramref name="Stuck"/> keeps only the Stuck Orders, or only the others.
/// </summary>
public sealed record AdminOrderFilter(
    CustomerOrderStatus? Status = null,
    int? RestaurantId = null,
    int? AgentId = null,
    DateTime? From = null,
    DateTime? To = null,
    bool? Stuck = null);
