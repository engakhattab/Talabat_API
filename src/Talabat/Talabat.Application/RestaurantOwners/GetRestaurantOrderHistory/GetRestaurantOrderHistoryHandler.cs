using Talabat.Application.Common.Paging;
using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.GetRestaurantOrderHistory;

/// <summary>
/// The paged history of one of the caller's restaurants (spec 013, user stories 17, 18 and 22). Paging follows the
/// platform's rules (page ≥ 1, size 1–50, real totals); another owner's restaurant and a missing one give the same
/// <see cref="ApplicationErrorCodes.RestaurantNotFound"/>.
/// </summary>
public sealed class GetRestaurantOrderHistoryHandler
{
    private readonly IRestaurantOwnerQueries _queries;

    public GetRestaurantOrderHistoryHandler(IRestaurantOwnerQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<PagedResult<OwnerOrder>>> Handle(
        GetRestaurantOrderHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var history = query.RestaurantId > 0
            ? await _queries.GetOrderHistoryAsync(
                query.OwnerId,
                query.RestaurantId,
                new PageRequest(query.Page, query.PageSize),
                cancellationToken)
            : null;

        return history is null
            ? UseCaseResult<PagedResult<OwnerOrder>>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.RestaurantNotFound, "Restaurant was not found."))
            : UseCaseResult<PagedResult<OwnerOrder>>.Success(history);
    }
}
