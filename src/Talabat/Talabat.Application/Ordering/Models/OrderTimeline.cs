namespace Talabat.Application.Ordering.Models;

/// <summary>
/// When each stage of an order was reached, in UTC (Phase 6b B1; frontend spec 008, boards 62 and 63, D15). A stage
/// not reached has no time: a kitchen may skip <c>Preparing</c>, and an order that ended early never reaches the rest.
/// <see cref="EndedAt"/> is the time of an early ending (rejected, cancelled or delivery failed); a delivered order has
/// <see cref="DeliveredAt"/> instead.
/// </summary>
public sealed record OrderTimeline(
    DateTime? AcceptedAt,
    DateTime? PreparingAt,
    DateTime? ReadyAt,
    DateTime? OnTheWayAt,
    DateTime? DeliveredAt,
    DateTime? EndedAt)
{
    public static readonly OrderTimeline Empty = new(null, null, null, null, null, null);
}
