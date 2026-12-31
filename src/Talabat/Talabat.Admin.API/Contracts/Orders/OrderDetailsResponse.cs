using Talabat.Admin.API.Contracts.RecordEntries;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>
/// One order: what was ordered, who it is between, the timelines of its fulfillment and its delivery, why it ended
/// early and its entries of the Record, newest first. <c>agent</c> and <c>delivery</c> are null while there is none.
/// </summary>
public sealed record OrderDetailsResponse(
    int Id,
    DateTime PlacedAt,
    CustomerOrderStatus Status,
    decimal Total,
    IReadOnlyList<OrderLineResponse> Lines,
    OrderPersonResponse Customer,
    OrderRestaurantResponse Restaurant,
    OrderPersonResponse? Agent,
    OrderAddressResponse DeliveryAddress,
    OrderFulfillmentResponse Fulfillment,
    OrderDeliveryResponse? Delivery,
    CancellationActor? CancelledBy,
    FulfillmentReasonCode? ReasonCode,
    string? ReasonNote,
    IReadOnlyList<RecordEntryResponse> RecordEntries);

public sealed record OrderLineResponse(int ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record OrderPersonResponse(int Id, string FullName, string? PhoneNumber, string? Email);

/// <summary><c>kitchenPhoneNumber</c> is the current owner's; null without an owner or a number.</summary>
public sealed record OrderRestaurantResponse(int Id, string Name, string? KitchenPhoneNumber);

public sealed record OrderAddressResponse(string Street, string City, string BuildingNumber, string? Floor);

public sealed record OrderFulfillmentResponse(
    OrderFulfillmentStatus Status,
    DateTime PlacedAt,
    DateTime AcceptanceDeadline,
    DateTime? AcceptedAt,
    DateTime? PreparingAt,
    DateTime? ReadyAt,
    DateTime? HandedOverAt,
    DateTime? RejectedAt,
    DateTime? CancelledAt);

public sealed record OrderDeliveryResponse(
    int Id,
    DeliveryStatus Status,
    DateTime? AssignedAt,
    DateTime? ArrivedAtRestaurantAt,
    DateTime? PickedUpAt,
    DateTime? OutForDeliveryAt,
    DateTime? DeliveredAt,
    DateTime? CancelledAt,
    DateTime? FailedAt);
