using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.GetMyRestaurant;

/// <summary>
/// One of the caller's restaurants (spec 013, user stories 10–12). Ownership is a scoped read, never a policy
/// (blueprint D5): another owner's restaurant and a missing one give the same
/// <see cref="ApplicationErrorCodes.RestaurantNotFound"/>, so restaurant ids cannot be probed.
/// </summary>
public sealed class GetMyRestaurantHandler
{
    private readonly IRestaurantOwnerQueries _queries;

    public GetMyRestaurantHandler(IRestaurantOwnerQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<OwnedRestaurantDetails>> Handle(
        GetMyRestaurantQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var restaurant = query.RestaurantId > 0
            ? await _queries.GetOwnedRestaurantAsync(query.OwnerId, query.RestaurantId, cancellationToken)
            : null;

        return restaurant is null
            ? UseCaseResult<OwnedRestaurantDetails>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.RestaurantNotFound, "Restaurant was not found."))
            : UseCaseResult<OwnedRestaurantDetails>.Success(restaurant);
    }
}
