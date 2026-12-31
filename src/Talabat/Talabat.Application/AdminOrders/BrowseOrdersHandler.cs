using Talabat.Application.Common;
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

        var inUtc = filter with { From = UtcInput.AsUtc(filter.From), To = UtcInput.AsUtc(filter.To) };

        return UseCaseResult<PagedResult<AdminOrderSummary>>.Success(
            await _queries.BrowseAsync(inUtc, page, cancellationToken));
    }
}
