using Talabat.Application.Common.Paging;

namespace Talabat.Application.AdminAgents;

/// <summary>The Admin's read side of the Delivery Agents (blueprint D9).</summary>
public interface IAdminAgentQueries
{
    /// <summary>
    /// The approved agents, the most recently seen first, and of equals the lower id first. Those not seen since their
    /// Availability last changed come last.
    /// <paramref name="free"/> keeps only the agents who can be sent an order now, or only the others.
    /// </summary>
    Task<PagedResult<AdminAgentSummary>> BrowseAsync(
        bool? free,
        PageRequest page,
        CancellationToken cancellationToken = default);
}
