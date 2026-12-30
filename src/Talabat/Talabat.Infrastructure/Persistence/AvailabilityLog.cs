using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence;

/// <summary>
/// The SQL that writes availability periods (ADR-0004). It is SQL and not tracked entities because it runs inside
/// <see cref="TalabatDbContext"/>'s own save, after the user row is written and while its changes are still pending.
/// </summary>
/// <remarks>
/// Locks, always in this order: the agent's user row, then their open period. The save that changes a state has
/// already locked the user row, so nothing else can move that agent's periods until it commits. The index hint keeps
/// each statement on one agent's rows: on a small table SQL Server prefers to scan them all, and two agents' claims
/// would then wait for each other.
/// </remarks>
internal static class AvailabilityLog
{
    public const string OpenPeriodIndex = "UX_AvailabilityPeriods_AgentId_Open";

    /// <summary>
    /// Ends the agent's open period and starts one in <paramref name="state"/>, unless the open one is already in that
    /// state. A period never ends before it started, even when two hosts' clocks differ slightly.
    /// </summary>
    public static FormattableString ChangeState(int agentId, DeliveryAgentStatus state, DateTime utcNow) =>
        $"""
        UPDATE [period]
        SET [EndedAt] = CASE WHEN [period].[StartedAt] > {utcNow} THEN [period].[StartedAt] ELSE {utcNow} END
        FROM [AvailabilityPeriods] AS [period] WITH (INDEX([UX_AvailabilityPeriods_AgentId_Open]))
        WHERE [period].[AgentId] = {agentId} AND [period].[EndedAt] IS NULL AND [period].[State] <> {(int)state};

        INSERT INTO [AvailabilityPeriods] ([AgentId], [State], [StartedAt])
        SELECT {agentId}, {(int)state}, {utcNow}
        WHERE NOT EXISTS (
            SELECT 1
            FROM [AvailabilityPeriods] AS [period] WITH (INDEX([UX_AvailabilityPeriods_AgentId_Open]))
            WHERE [period].[AgentId] = {agentId} AND [period].[EndedAt] IS NULL);
        """;
}
