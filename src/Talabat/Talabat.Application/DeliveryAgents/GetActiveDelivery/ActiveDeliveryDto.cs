using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.DeliveryAgents.GetActiveDelivery;

public sealed record ActiveDeliveryDto(
    int Id,
    int OrderId,
    int RestaurantId,
    DeliveryStatus Status,
    string RestaurantName,
    string PickupStreet,
    string PickupCity,
    string PickupBuildingNumber,
    string? PickupFloor,
    string DropOffStreet,
    string DropOffCity,
    string DropOffBuildingNumber,
    string? DropOffFloor,
    string? CustomerPhoneNumber,
    DateTime? AssignedAt,
    OrderFulfillmentStatus FulfillmentStatus,
    decimal OrderTotal,
    int DishCount,
    string CustomerFirstName);
