using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.RestaurantOwner.API.Contracts.Orders;

// The owner's order commands (spec 013 "API contract", issue #74). Requests and responses have the Admin endpoints'
// names and shapes (Talabat.Admin.API.Contracts.Orders), so a client handles both the same way; only the allowed
// reason codes differ, and the domain enforces those (design D13).

/// <summary>A reject reason code (ItemsUnavailable, RestaurantBusy, RestaurantClosing or Other) and an optional note, required for Other.</summary>
public sealed record RejectOrderRequest(FulfillmentReasonCode? ReasonCode, string? Note);

/// <summary>A restaurant cancellation reason code (ItemsUnavailable, KitchenIssue or Other) and an optional note, required for Other.</summary>
public sealed record CancelOrderRequest(FulfillmentReasonCode? ReasonCode, string? Note);

public sealed record AcceptOrderResponse(int OrderId, string FulfillmentStatus, int DeliveryId, DateTime AcceptedAt);

public sealed record RejectOrderResponse(
    int OrderId,
    string FulfillmentStatus,
    FulfillmentReasonCode ReasonCode,
    DateTime RejectedAt);

public sealed record StartPreparingResponse(int OrderId, string FulfillmentStatus, DateTime PreparingAt);

public sealed record MarkReadyResponse(int OrderId, string FulfillmentStatus, DateTime ReadyAt);

public sealed record CancelOrderResponse(
    int OrderId,
    string FulfillmentStatus,
    CancellationActor CancelledBy,
    FulfillmentReasonCode ReasonCode,
    DateTime CancelledAt);
