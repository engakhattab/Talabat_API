using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.Fulfillment.CancelOrder;

public sealed record CancelledFulfillment(
    int OrderId,
    CancellationActor CancelledBy,
    FulfillmentReasonCode ReasonCode,
    DateTime CancelledAt);
