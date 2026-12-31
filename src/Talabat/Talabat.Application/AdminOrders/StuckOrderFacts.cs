using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.AdminOrders;

/// <summary>What <see cref="StuckOrderRule"/> needs to know about one order.</summary>
public sealed class StuckOrderFacts
{
    public required int OrderId { get; init; }

    public required OrderFulfillmentStatus Fulfillment { get; init; }

    /// <summary>Null when the order has no delivery.</summary>
    public DeliveryStatus? Delivery { get; init; }

    public DateTime AcceptanceDeadline { get; init; }

    public DateTime? AcceptedAt { get; init; }

    public DateTime? ReadyAt { get; init; }

    /// <summary>The last Release, which the Record keeps; the delivery itself does not.</summary>
    public DateTime? LastReleasedAt { get; init; }

    public DateTime? AssignedAt { get; init; }

    public DateTime? ArrivedAtRestaurantAt { get; init; }

    public DateTime? PickedUpAt { get; init; }

    public DateTime? FailedAt { get; init; }
}

/// <summary>One Stuck Order.</summary>
public sealed class StuckOrder
{
    public required int OrderId { get; init; }

    public required StuckOrderProblem Problem { get; init; }

    /// <summary>The moment the order became stuck.</summary>
    public required DateTime BeganAt { get; init; }
}
