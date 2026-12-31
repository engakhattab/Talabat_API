using Talabat.Application.Ordering.Status;

namespace Talabat.Application.AdminOrders;

/// <summary>One row of the Admin's list of orders.</summary>
/// <param name="AgentId">The Delivery Agent who holds, or finished with, the order's delivery now.</param>
public sealed record AdminOrderSummary(
    int Id,
    DateTime PlacedAt,
    CustomerOrderStatus Status,
    decimal Total,
    int RestaurantId,
    string RestaurantName,
    int CustomerId,
    string CustomerName,
    int? AgentId,
    string? AgentName);
