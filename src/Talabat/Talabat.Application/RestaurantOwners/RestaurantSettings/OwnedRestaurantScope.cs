using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Exceptions;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.RestaurantOwners.RestaurantSettings;

/// <summary>
/// The shape of every owner settings command (spec 013 "Catalog and settings commands"): an ownership-scoped load of the
/// restaurant, one domain transition, one save, then the restaurant's details as they now are. Another owner's
/// restaurant and a missing one give the same <see cref="ApplicationErrorCodes.RestaurantNotFound"/> (blueprint D5),
/// and nothing is changed or saved for them.
/// </summary>
public sealed class OwnedRestaurantScope
{
    private readonly IRestaurantRepository _restaurants;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRestaurantOwnerQueries _queries;

    public OwnedRestaurantScope(
        IRestaurantRepository restaurants,
        IUnitOfWork unitOfWork,
        IRestaurantOwnerQueries queries)
    {
        _restaurants = restaurants ?? throw new ArgumentNullException(nameof(restaurants));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<OwnedRestaurantDetails>> UpdateAsync(
        int ownerId,
        int restaurantId,
        Action<Restaurant> transition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transition);

        var restaurant = restaurantId > 0
            ? await _restaurants.GetByIdWithProductsAsync(restaurantId, cancellationToken)
            : null;
        if (restaurant is null || restaurant.OwnerId != ownerId)
        {
            return NotFound();
        }

        try
        {
            transition(restaurant);
        }
        catch (Exception exception) when (exception is DomainException or ArgumentException)
        {
            return UseCaseResult<OwnedRestaurantDetails>.Failure(DomainExceptionMapper.Map(exception));
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var details = await _queries.GetOwnedRestaurantAsync(ownerId, restaurantId, cancellationToken);
        return details is null ? NotFound() : UseCaseResult<OwnedRestaurantDetails>.Success(details);
    }

    private static UseCaseResult<OwnedRestaurantDetails> NotFound() =>
        UseCaseResult<OwnedRestaurantDetails>.Failure(
            DomainExceptionMapper.NotFound(ApplicationErrorCodes.RestaurantNotFound, "Restaurant was not found."));
}
