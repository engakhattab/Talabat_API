using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.GetMyRestaurants;

/// <summary>"My restaurants" for the calling Restaurant Owner (spec 013, user stories 7–9).</summary>
public sealed class GetMyRestaurantsHandler
{
    private readonly IRestaurantOwnerQueries _queries;

    public GetMyRestaurantsHandler(IRestaurantOwnerQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<IReadOnlyList<OwnedRestaurantSummary>>> Handle(
        GetMyRestaurantsQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var restaurants = await _queries.GetOwnedRestaurantsAsync(query.OwnerId, cancellationToken);
        return UseCaseResult<IReadOnlyList<OwnedRestaurantSummary>>.Success(restaurants);
    }
}
