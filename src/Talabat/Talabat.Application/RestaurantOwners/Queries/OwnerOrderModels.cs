using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.RestaurantOwners.Queries;

/// <summary>One line of an order as placed: the product name and prices are checkout's snapshot, not today's menu.</summary>
public sealed record OwnerOrderLine(int ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal);

/// <summary>
/// An order as its restaurant's owner sees it (spec 013 "Application", Q7, Q8, Q20). People appear by first name only:
/// <see cref="CustomerFirstName"/> always, <see cref="DeliveryAgentFirstName"/> once an agent has claimed the delivery.
/// No address, phone, email or full name exists on this model, so none can reach an owner.
/// <see cref="AcceptanceDeadline"/> is the stored time the restaurant has to answer by; nothing acts on it before Phase 11.
/// <see cref="DeliveryStatus"/> is null before acceptance (acceptance creates the delivery).
/// <see cref="CancelledBy"/>, <see cref="ReasonCode"/> and <see cref="ReasonNote"/> describe how the order ended; a
/// rejection records a reason but no canceller.
/// </summary>
public sealed record OwnerOrder(
    int Id,
    int RestaurantId,
    DateTime PlacedAt,
    DateTime AcceptanceDeadline,
    IReadOnlyList<OwnerOrderLine> Lines,
    decimal Total,
    OrderFulfillmentStatus FulfillmentStatus,
    string CustomerFirstName,
    DeliveryStatus? DeliveryStatus,
    string? DeliveryAgentFirstName,
    CancellationActor? CancelledBy,
    FulfillmentReasonCode? ReasonCode,
    string? ReasonNote);
