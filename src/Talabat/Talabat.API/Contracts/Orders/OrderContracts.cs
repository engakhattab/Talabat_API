using Talabat.Application.Ordering.Status;
using Talabat.Customer.API.Contracts.Common;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Customer.API.Contracts.Orders;

public sealed record OrderListResponse(
    IReadOnlyCollection<OrderSummaryDto> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record OrderSummaryDto(
    int Id,
    int RestaurantId,
    string RestaurantName,
    MoneyDto Total,
    DateTime PlacedAt,
    int ItemCount,
    CustomerOrderStatus Status,
    bool DeliveryAgentAssigned);

public sealed record OrderDetailResponse(
    int Id,
    int CustomerId,
    int RestaurantId,
    string RestaurantName,
    OrderDeliveryAddressDto DeliveryAddress,
    IReadOnlyCollection<OrderLineItemDto> Items,
    MoneyDto Total,
    DateTime PlacedAt,
    CustomerOrderStatus Status,
    bool DeliveryAgentAssigned,
    CancellationActor? CancelledBy,
    FulfillmentReasonCode? ReasonCode,
    OrderTimelineDto Timeline,
    string? DeliveryAgentFirstName);

/// <summary>
/// When each stage of the order was reached, in UTC; <c>null</c> for a stage not reached (a kitchen may skip
/// Preparing). <c>EndedAt</c> is the time of an early ending: rejected, cancelled or delivery failed. Phase 6b B1.
/// </summary>
public sealed record OrderTimelineDto(
    DateTime? AcceptedAt,
    DateTime? PreparingAt,
    DateTime? ReadyAt,
    DateTime? OnTheWayAt,
    DateTime? DeliveredAt,
    DateTime? EndedAt);

public sealed record OrderDeliveryAddressDto(
    string Street,
    string City,
    string BuildingNumber,
    string? Floor);

public sealed record OrderLineItemDto(
    string ProductName,
    MoneyDto UnitPrice,
    int Quantity,
    MoneyDto LineTotal,
    int ProductId);

/// <summary>An optional customer reason code (design D13) and note; the note is required when the code is Other.</summary>
public sealed record CancelOrderRequest(FulfillmentReasonCode? ReasonCode, string? Note);

public sealed record CancelOrderResponse(
    int OrderId,
    CustomerOrderStatus Status,
    FulfillmentReasonCode? ReasonCode,
    DateTime CancelledAt);
