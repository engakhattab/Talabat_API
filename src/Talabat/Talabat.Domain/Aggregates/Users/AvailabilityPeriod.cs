namespace Talabat.Domain.Aggregates.Users;

/// <summary>
/// One stretch of time a Delivery Agent spent in one Availability state (ADR-0004). The current state stays on
/// <see cref="User"/>, which decides who may claim. Periods are history: they decide what is counted, and whom
/// an Admin can send.
/// No use case writes them: a change of state is written when the user is saved, a sighting when the agent's app asks.
/// </summary>
public sealed class AvailabilityPeriod
{
    /// <summary>The app asks every few seconds; once a minute is enough to know that the agent is there.</summary>
    private static readonly TimeSpan SightingInterval = TimeSpan.FromMinutes(1);

    /// <summary>An Available agent away for longer than this had closed the app and could not work.</summary>
    private static readonly TimeSpan LongestAbsence = TimeSpan.FromMinutes(15);

    private AvailabilityPeriod()
    {
    }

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

    /// <summary>
    /// The last moment the agent is known to have been in this state. Before anyone has seen them that is the start, so
    /// an agent freed by an Admin at night and first seen next morning is not counted for the night.
    /// </summary>
    public DateTime LastKnownAt => LastSeenAt ?? StartedAt;

    /// <summary>
    /// Whether the agent, seen now, was away for too long to still be in this period. Only an Available agent can be:
    /// a Busy one is on the road with a locked screen.
    /// </summary>
    public bool WasLeftBefore(DateTime seenAt) =>
        State == DeliveryAgentStatus.Available && seenAt - LastKnownAt > LongestAbsence;

    /// <summary>Whether seeing the agent now is worth writing down.</summary>
    public bool IsDueForSighting(DateTime seenAt) =>
        LastSeenAt is not { } lastSeenAt || seenAt - lastSeenAt >= SightingInterval;

    /// <summary>Whether the agent could take an order now.</summary>
    public bool IsFreeAt(DateTime now) =>
        State == DeliveryAgentStatus.Available
        && EndedAt is null
        // Seen is the agent's own app asking, so an agent nobody has seen in this period isn't free.
        && LastSeenAt is { } lastSeenAt
        && now - lastSeenAt <= LongestAbsence;

    /// <summary>
    /// How much of the time between <paramref name="from"/> and <paramref name="to"/> the agent could work. A Busy
    /// period counts whole. An Available one counts until the agent was last seen, also while it is open, so one in
    /// which nobody saw them counts for nothing.
    /// </summary>
    /// <param name="to">Never later than now: an open Busy period counts up to this moment.</param>
    public TimeSpan GetCountedTime(DateTime from, DateTime to)
    {
        var countedUntil = State switch
        {
            DeliveryAgentStatus.Busy => EndedAt ?? to,
            DeliveryAgentStatus.Available => LastKnownAt,
            _ => StartedAt
        };

        var start = StartedAt > from ? StartedAt : from;
        var end = countedUntil < to ? countedUntil : to;

        return end > start ? end - start : TimeSpan.Zero;
    }
}
