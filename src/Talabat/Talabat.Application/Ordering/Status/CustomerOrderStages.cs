using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.Ordering.Status;

/// <summary>
/// The stored statuses one <see cref="CustomerOrderStatus"/> comes from: one fulfillment status with any of these
/// delivery statuses, where null is an order with no delivery.
/// </summary>
public sealed record CustomerOrderStages(
    OrderFulfillmentStatus Fulfillment,
    IReadOnlyList<DeliveryStatus?> Deliveries);
