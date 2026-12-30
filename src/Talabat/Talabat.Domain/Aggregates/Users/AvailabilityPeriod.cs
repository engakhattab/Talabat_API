namespace Talabat.Domain.Aggregates.Users;

/// <summary>
/// One stretch of time a Delivery Agent spent in one Availability state (ADR-0004). The current state stays on
/// <see cref="User"/>, which decides who may claim. Periods are history: they decide only what is counted.
/// They are written when the user is saved, never by a use case.
/// </summary>
public sealed class AvailabilityPeriod
{
    public AvailabilityPeriod(
        int agentId,
        DeliveryAgentStatus state,
        DateTime startedAt,
        DateTime? lastSeenAt = null,
        DateTime? endedAt = null)
    {
        AgentId = agentId;
        State = state;
        StartedAt = startedAt;
        LastSeenAt = lastSeenAt;
        EndedAt = endedAt;
    }

    public int Id { get; private set; }

    public int AgentId { get; private set; }

    public DeliveryAgentStatus State { get; private set; }

    public DateTime StartedAt { get; private set; }

    /// <summary>The last request of the agent's app in this period, or null when there was none.</summary>
    public DateTime? LastSeenAt { get; private set; }

    /// <summary>Null while the period is open. An agent has at most one open period.</summary>
    public DateTime? EndedAt { get; private set; }
}
