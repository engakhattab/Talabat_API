using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Ordering.Models;

/// <summary>
/// One order as its Customer sees it. <see cref="DeliveryAgentFirstName"/> is set only while an agent holds the
/// delivery; it is the only thing about the agent a Customer gets (frontend spec 008, D13).
/// </summary>
public sealed record OrderDetails(
    int Id,
    int CustomerId,
    int RestaurantId,
    string RestaurantName,
    DateTime CreatedAtUtc,
    OrderDeliveryAddress DeliveryAddress,
    IReadOnlyCollection<OrderLineItem> Items,
    Money TotalAmount,
    CustomerOrderStatus Status,
    bool DeliveryAgentAssigned,
    CancellationActor? CancelledBy,
    FulfillmentReasonCode? ReasonCode,
    OrderTimeline Timeline,
    string? DeliveryAgentFirstName);
