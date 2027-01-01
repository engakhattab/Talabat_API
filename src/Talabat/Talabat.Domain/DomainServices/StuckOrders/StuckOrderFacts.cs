using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Domain.DomainServices.StuckOrders;

/// <summary>
/// What <see cref="StuckOrderDomainService"/> needs to know about one order: the stages of its fulfillment and delivery
/// and when they were reached. A read side fills it, so no aggregate has to be loaded to judge an order.
/// </summary>
public sealed class StuckOrderFacts
{
    public required int OrderId { get; init; }

    public required OrderFulfillmentStatus Fulfillment { get; init; }

    /// <summary>Null when the order has no delivery.</summary>
    public DeliveryStatus? Delivery { get; init; }

    public required DateTime PlacedAt { get; init; }

    public required DateTime AcceptanceDeadline { get; init; }

    public DateTime? AcceptedAt { get; init; }

    public DateTime? ReadyAt { get; init; }

    /// <summary>The last Release, which the Record keeps; the delivery itself does not.</summary>
    public DateTime? LastReleasedAt { get; init; }

    public DateTime? AssignedAt { get; init; }

    public DateTime? ArrivedAtRestaurantAt { get; init; }

    public DateTime? PickedUpAt { get; init; }

    public DateTime? FailedAt { get; init; }

    /// <summary>When the failure was settled by a Resolution; null while it has none.</summary>
    public DateTime? ResolvedAt { get; init; }
}
