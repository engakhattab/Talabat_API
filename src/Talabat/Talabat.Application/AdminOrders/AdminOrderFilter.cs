using Talabat.Application.Ordering.Status;

namespace Talabat.Application.AdminOrders;

/// <summary>What to show of the orders; every value given narrows the list.</summary>
public sealed record AdminOrderFilter(CustomerOrderStatus? Status = null);
