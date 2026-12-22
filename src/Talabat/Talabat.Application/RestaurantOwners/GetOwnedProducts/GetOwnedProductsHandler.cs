using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.GetOwnedProducts;

/// <summary>
/// The full catalog of one of the caller's restaurants, unavailable products included (user story 44). Another owner's
/// restaurant and a missing one give the same <see cref="ApplicationErrorCodes.RestaurantNotFound"/> (blueprint D5).
/// </summary>
public sealed class GetOwnedProductsHandler
{
    private readonly IRestaurantOwnerQueries _queries;

    public GetOwnedProductsHandler(IRestaurantOwnerQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<IReadOnlyList<OwnedProduct>>> Handle(
        GetOwnedProductsQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var products = query.RestaurantId > 0
            ? await _queries.GetOwnedProductsAsync(query.OwnerId, query.RestaurantId, cancellationToken)
            : null;

        return products is null
            ? UseCaseResult<IReadOnlyList<OwnedProduct>>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.RestaurantNotFound, "Restaurant was not found."))
            : UseCaseResult<IReadOnlyList<OwnedProduct>>.Success(products);
    }
}
