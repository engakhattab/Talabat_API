using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.GetActiveOrders;

/// <summary>
/// The active board of one of the caller's restaurants (spec 013 Q8, user stories 13–16, 21). Another owner's
/// restaurant and a missing one give the same <see cref="ApplicationErrorCodes.RestaurantNotFound"/> (blueprint D5).
/// </summary>
public sealed class GetActiveOrdersHandler
{
    private readonly IRestaurantOwnerQueries _queries;

    public GetActiveOrdersHandler(IRestaurantOwnerQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<IReadOnlyList<OwnerOrder>>> Handle(
        GetActiveOrdersQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var orders = query.RestaurantId > 0
            ? await _queries.GetActiveOrdersAsync(query.OwnerId, query.RestaurantId, cancellationToken)
            : null;

        return orders is null
            ? UseCaseResult<IReadOnlyList<OwnerOrder>>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.RestaurantNotFound, "Restaurant was not found."))
            : UseCaseResult<IReadOnlyList<OwnerOrder>>.Success(orders);
    }
}
