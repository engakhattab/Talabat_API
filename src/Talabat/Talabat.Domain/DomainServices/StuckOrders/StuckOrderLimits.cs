namespace Talabat.Domain.DomainServices.StuckOrders;

/// <summary>
/// How long an order may wait at a step before it is a Stuck Order, bound and validated by Infrastructure from the
/// <c>StuckOrders</c> configuration section. An unanswered order has no limit here: its Acceptance Deadline is one.
/// </summary>
public sealed class StuckOrderLimits
{
    public const string SectionName = "StuckOrders";

    /// <summary>From Acceptance until the food is ready.</summary>
    public TimeSpan KitchenSlow { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>From the food being ready, or a later Release, until a claim.</summary>
    public TimeSpan NoAgent { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>From the claim until the Delivery Agent is at the restaurant.</summary>
    public TimeSpan AgentNotArrived { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>From the food and the Delivery Agent both being there until the Hand-over.</summary>
    public TimeSpan FoodNotPickedUp { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>From pickup until the drop-off.</summary>
    public TimeSpan DropOffLate { get; init; } = TimeSpan.FromMinutes(45);
}
