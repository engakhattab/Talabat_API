using Talabat.Application.Common.Paging;
using Talabat.Application.Common.Results;

namespace Talabat.Application.AdminOrders;

/// <summary>A page of the orders, for an Admin.</summary>
public sealed class BrowseOrdersHandler
{
    private readonly IAdminOrderQueries _queries;

    public BrowseOrdersHandler(IAdminOrderQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<PagedResult<AdminOrderSummary>>> Handle(
        AdminOrderFilter filter,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        return UseCaseResult<PagedResult<AdminOrderSummary>>.Success(
            await _queries.BrowseAsync(filter, page, cancellationToken));
    }
}
