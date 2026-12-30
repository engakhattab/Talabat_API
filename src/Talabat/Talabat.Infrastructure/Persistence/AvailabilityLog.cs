using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence;

/// <summary>
/// The SQL that ends and starts availability periods (ADR-0004). It is SQL and not tracked entities because it runs
/// inside <see cref="TalabatDbContext"/>'s own save, after the user row is written and while its changes are pending.
/// </summary>
/// <remarks>
/// A poll must never make a claim fail, so both take their locks in the same order: the agent's user row, then the
/// open-period index, then the period. The save that changes a state has already locked the user row by writing it;
/// <see cref="StartAgain"/> locks it without writing, which leaves its version alone. XLOCK takes the index entry at
/// once instead of after the period, the order in which readers take the two. The index hint keeps each statement on
/// one agent's rows: on a small table SQL Server prefers to scan them all, and two agents' claims would then wait for
/// each other.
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
        FROM [AvailabilityPeriods] AS [period] WITH (XLOCK, INDEX([UX_AvailabilityPeriods_AgentId_Open]))
        WHERE [period].[AgentId] = {agentId} AND [period].[EndedAt] IS NULL AND [period].[State] <> {(int)state};

        INSERT INTO [AvailabilityPeriods] ([AgentId], [State], [StartedAt])
        SELECT {agentId}, {(int)state}, {utcNow}
        WHERE NOT EXISTS (
            SELECT 1
            FROM [AvailabilityPeriods] AS [period] WITH (INDEX([UX_AvailabilityPeriods_AgentId_Open]))
            WHERE [period].[AgentId] = {agentId} AND [period].[EndedAt] IS NULL);
        """;

    /// <summary>
    /// Ends a period the agent had left at the last moment they were known to be there, and starts another in the same
    /// state now. Does nothing when someone else ended the period, or saw the agent, in the meantime.
    /// </summary>
    public static FormattableString StartAgain(AvailabilityPeriod left, DateTime utcNow) =>
        $"""
        DECLARE @agent int;
        SELECT @agent = [Id] FROM [AspNetUsers] WITH (UPDLOCK) WHERE [Id] = {left.AgentId};

        UPDATE [period]
        SET [EndedAt] = {left.LastKnownAt}
        FROM [AvailabilityPeriods] AS [period] WITH (XLOCK, INDEX([UX_AvailabilityPeriods_AgentId_Open]))
        WHERE [period].[AgentId] = {left.AgentId} AND [period].[EndedAt] IS NULL AND [period].[Id] = {left.Id}
            AND COALESCE([period].[LastSeenAt], [period].[StartedAt]) = {left.LastKnownAt};

        IF @@ROWCOUNT = 1
            INSERT INTO [AvailabilityPeriods] ([AgentId], [State], [StartedAt], [LastSeenAt])
            VALUES ({left.AgentId}, {(int)left.State}, {utcNow}, {utcNow});
        """;
}
