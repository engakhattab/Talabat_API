using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.RestaurantOwner.API.Contracts.Orders;

/// <summary>One line as placed: name and prices are checkout's snapshot, not today's menu.</summary>
public sealed record OwnerOrderLineResponse(int ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal);

/// <summary>
/// One entry of a restaurant's active board. People appear by first name only. <c>acceptanceDeadline</c> is the stored
/// time (UTC) the restaurant has to accept or reject by; it is always returned and matters only while the order is
/// AwaitingRestaurant. <c>deliveryStatus</c> is null before
/// the order is accepted; <c>deliveryAgentFirstName</c> is null until a Delivery Agent claims the delivery.
/// </summary>
public sealed record OwnerActiveOrderResponse(
    int Id,
    int RestaurantId,
    DateTime PlacedAt,
    DateTime AcceptanceDeadline,
    IReadOnlyList<OwnerOrderLineResponse> Items,
    decimal Total,
    OrderFulfillmentStatus FulfillmentStatus,
    string CustomerFirstName,
    DeliveryStatus? DeliveryStatus,
    string? DeliveryAgentFirstName);

/// <summary>
/// An order with how it ended: a history entry or one order's details. <c>cancelledBy</c> is set only for a
/// cancellation (a rejection records a reason but no canceller); <c>reasonCode</c> and <c>reasonNote</c> are set for
/// rejections and for cancellations that gave them.
/// </summary>
public sealed record OwnerOrderResponse(
    int Id,
    int RestaurantId,
    DateTime PlacedAt,
    IReadOnlyList<OwnerOrderLineResponse> Items,
    decimal Total,
    OrderFulfillmentStatus FulfillmentStatus,
    string CustomerFirstName,
    DeliveryStatus? DeliveryStatus,
    string? DeliveryAgentFirstName,
    CancellationActor? CancelledBy,
    FulfillmentReasonCode? ReasonCode,
    string? ReasonNote);

/// <summary>A page of a restaurant's finished orders, newest first; <c>totalCount</c> counts every page.</summary>
public sealed record OwnerOrderHistoryResponse(
    IReadOnlyList<OwnerOrderResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
