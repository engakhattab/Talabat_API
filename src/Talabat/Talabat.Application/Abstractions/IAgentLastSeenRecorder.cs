namespace Talabat.Application.Abstractions;

/// <summary>Keeps when a Delivery Agent's app was last there (spec 014, "Availability log").</summary>
public interface IAgentLastSeenRecorder
{
    /// <summary>
    /// Notes that the agent is there now. An Available agent who was away for more than 15 minutes starts a new period.
    /// Never writes the agent's user row, whose version guards claims.
    /// </summary>
    Task RecordAsync(int agentId, CancellationToken cancellationToken = default);
}
