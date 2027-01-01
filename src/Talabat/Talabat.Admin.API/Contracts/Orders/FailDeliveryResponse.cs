using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.Orders;

public sealed record FailDeliveryResponse(
    int OrderId,
    int DeliveryId,
    int AgentId,
    string DeliveryStatus,
    FulfillmentReasonCode ReasonCode,
    DateTime FailedAt);
