using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.DeliveryManagement;

namespace Talabat.Application.DeliveryAgents.GetDeliveryHistory;

public sealed record DeliveryHistoryDto(
    int Id,
    int OrderId,
    int RestaurantId,
    DeliveryStatus Status,
    string Street,
    string City,
    string BuildingNumber,
    string? Floor,
    DateTime? AssignedAt,
    DateTime? DeliveredAt,
    FulfillmentReasonCode? ReasonCode);
