using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.Fulfillment.CancelOrder;

public sealed record CancelFulfillmentCommand(
    int OrderId,
    FulfillmentActor Actor,
    FulfillmentReasonCode? ReasonCode,
    string? Note);
