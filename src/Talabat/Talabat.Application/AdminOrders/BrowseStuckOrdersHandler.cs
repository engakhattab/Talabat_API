using Talabat.Application.Common.Paging;
using Talabat.Application.Common.Results;

namespace Talabat.Application.AdminOrders;

/// <summary>A page of the Stuck Orders, for an Admin.</summary>
public sealed class BrowseStuckOrdersHandler
{
    private readonly IAdminOrderQueries _queries;

    public BrowseStuckOrdersHandler(IAdminOrderQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<PagedResult<StuckOrderSummary>>> Handle(
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        return UseCaseResult<PagedResult<StuckOrderSummary>>.Success(
            await _queries.BrowseStuckAsync(page, cancellationToken));
    }
}
