using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.Orders;

public sealed record CancelOrderResponse(
    int OrderId,
    string FulfillmentStatus,
    CancellationActor CancelledBy,
    FulfillmentReasonCode ReasonCode,
    DateTime CancelledAt);
