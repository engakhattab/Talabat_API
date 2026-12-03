using Talabat.Application.Ordering.Status;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Ordering.Models;

public sealed record OrderSummary(
    int Id,
    int RestaurantId,
    string RestaurantName,
    DateTime CreatedAtUtc,
    Money TotalAmount,
    int ItemCount,
    CustomerOrderStatus Status,
    bool DeliveryAgentAssigned);
