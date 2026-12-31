namespace Talabat.Domain.DomainServices.StuckOrders;

/// <summary>One Stuck Order.</summary>
public sealed record StuckOrder
{
    private static readonly TimeSpan HandlingLasts = TimeSpan.FromMinutes(15);

    public required int OrderId { get; init; }

    public required StuckOrderProblem Problem { get; init; }

    /// <summary>When the step the order is waiting at started.</summary>
    public required DateTime WaitingSince { get; init; }

    /// <summary>The moment the order became stuck.</summary>
    public required DateTime BeganAt { get; init; }

    /// <summary>
    /// Since when the order has been stuck without a break. Earlier than <see cref="BeganAt"/> when an older problem
    /// lasted until this one began.
    /// </summary>
    public required DateTime StuckSince { get; init; }

    /// <summary>
    /// Whether an Admin whose last step on the order was then is still Handling it. A step from before the order was
    /// stuck does not count, so an old name does not come back when the order gets stuck again. Nor does the step that
    /// made it stuck: it was not made on a Stuck Order.
    /// </summary>
    public bool IsHandledAt(DateTime now, DateTime lastStepAt) =>
        lastStepAt > StuckSince && now < lastStepAt + HandlingLasts;
}
