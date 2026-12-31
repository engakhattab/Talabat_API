namespace Talabat.Domain.DomainServices.StuckOrders;

/// <summary>One Stuck Order.</summary>
public sealed record StuckOrder
{
    public required int OrderId { get; init; }

    public required StuckOrderProblem Problem { get; init; }

    /// <summary>When the step the order is waiting at started.</summary>
    public required DateTime WaitingSince { get; init; }

    /// <summary>The moment the order became stuck.</summary>
    public required DateTime BeganAt { get; init; }
}
