using Talabat.Application.AdminAgents;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Admin.API.Contracts.Agents;

/// <summary>
/// One approved Delivery Agent. <c>lastSeenAt</c> is null when their app has not asked anything since their state last
/// changed.
/// </summary>
public sealed record AgentSummaryResponse(
    int Id,
    string FullName,
    string? PhoneNumber,
    string? Email,
    VehicleType? VehicleType,
    DeliveryAgentStatus Status,
    DateTime? LastSeenAt)
{
    public static AgentSummaryResponse From(AdminAgentSummary agent) =>
        new(
            agent.Id,
            agent.FullName,
            agent.PhoneNumber,
            agent.Email,
            agent.VehicleType,
            agent.Status,
            agent.LastSeenAt);
}

/// <summary>A page of the agents, the most recently seen first; <c>totalCount</c> counts every page.</summary>
public sealed record AgentPageResponse(
    IReadOnlyList<AgentSummaryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
