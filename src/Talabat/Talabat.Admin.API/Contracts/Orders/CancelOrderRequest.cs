using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>An Admin cancellation reason code (design D13) and an optional note, required when the code is Other.</summary>
public sealed record CancelOrderRequest(FulfillmentReasonCode? ReasonCode, string? Note);
