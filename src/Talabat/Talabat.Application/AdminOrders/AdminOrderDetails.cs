using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.AdminOrders;

/// <summary>One order as an Admin reads it, without its Record entries.</summary>
/// <param name="Agent">
/// The Delivery Agent who holds, or finished with, the delivery now; also after a cancel, which keeps them.
/// </param>
/// <param name="ReasonCode">Why the order was rejected or cancelled, or why its delivery failed.</param>
/// <param name="ReasonNote">The free text with that code. Admins see it; customers never do.</param>
/// <param name="Resolution">How a delivery failure was settled; null until an Admin records it.</param>
public sealed record AdminOrderDetails(
    int Id,
    DateTime PlacedAt,
    CustomerOrderStatus Status,
    decimal Total,
    IReadOnlyList<AdminOrderLine> Lines,
    AdminOrderPerson Customer,
    AdminOrderRestaurant Restaurant,
    AdminOrderPerson? Agent,
    AdminOrderAddress DeliveryAddress,
    AdminOrderFulfillment Fulfillment,
    AdminOrderDelivery? Delivery,
    CancellationActor? CancelledBy,
    FulfillmentReasonCode? ReasonCode,
    string? ReasonNote,
    AdminOrderResolution? Resolution);

public sealed record AdminOrderLine(int ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record AdminOrderPerson(int Id, string FullName, string? PhoneNumber, string? Email);

/// <param name="Name">The name the order was placed under, which is what the customer sees.</param>
/// <param name="KitchenPhoneNumber">The current owner's number; a restaurant has none of its own.</param>
public sealed record AdminOrderRestaurant(int Id, string Name, string? KitchenPhoneNumber);

public sealed record AdminOrderAddress(string Street, string City, string BuildingNumber, string? Floor);

public sealed record AdminOrderResolution(ResolutionOutcome Outcome, string? Note, DateTime ResolvedAt);

/// <summary>The fulfillment's timeline, in the restaurant's kitchen.</summary>
public sealed record AdminOrderFulfillment(
    OrderFulfillmentStatus Status,
    DateTime PlacedAt,
    DateTime AcceptanceDeadline,
    DateTime? AcceptedAt,
    DateTime? PreparingAt,
    DateTime? ReadyAt,
    DateTime? HandedOverAt,
    DateTime? RejectedAt,
    DateTime? CancelledAt);

/// <summary>The delivery's timeline, on the road. A release clears the claim's times; the Record keeps them.</summary>
public sealed record AdminOrderDelivery(
    int Id,
    DeliveryStatus Status,
    DateTime? AssignedAt,
    DateTime? ArrivedAtRestaurantAt,
    DateTime? PickedUpAt,
    DateTime? OutForDeliveryAt,
    DateTime? DeliveredAt,
    DateTime? CancelledAt,
    DateTime? FailedAt);
