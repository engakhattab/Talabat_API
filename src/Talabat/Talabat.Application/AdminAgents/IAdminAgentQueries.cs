using Talabat.Application.Common.Paging;

namespace Talabat.Application.AdminAgents;

/// <summary>The Admin's read side of the Delivery Agents (blueprint D9).</summary>
public interface IAdminAgentQueries
{
    /// <summary>
    /// The approved agents, the most recently seen first, those never seen last, and of equals the lower id first.
    /// <paramref name="free"/> keeps only the agents who can be sent an order now, or only the others.
    /// </summary>
    Task<PagedResult<AdminAgentSummary>> BrowseAsync(
        bool? free,
        PageRequest page,
        CancellationToken cancellationToken = default);
}
