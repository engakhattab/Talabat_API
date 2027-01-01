using Talabat.Application.Common.Paging;
using Talabat.Application.Common.Results;

namespace Talabat.Application.AdminAgents;

/// <summary>A page of the Delivery Agents, for an Admin.</summary>
public sealed class BrowseAgentsHandler
{
    private readonly IAdminAgentQueries _queries;

    public BrowseAgentsHandler(IAdminAgentQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<PagedResult<AdminAgentSummary>>> Handle(
        bool? free,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        return UseCaseResult<PagedResult<AdminAgentSummary>>.Success(
            await _queries.BrowseAsync(free, page, cancellationToken));
    }
}
