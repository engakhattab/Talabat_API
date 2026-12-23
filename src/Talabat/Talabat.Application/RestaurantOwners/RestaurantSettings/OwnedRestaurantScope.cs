using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Exceptions;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.RestaurantOwners.RestaurantSettings;

/// <summary>
/// The shape of every owner catalog and settings command (spec 013 "Catalog and settings commands"): an ownership-scoped
/// load of the restaurant, one domain transition, one save, then what changed as it is now stored. Another owner's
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

    /// <summary>Changes the restaurant itself and returns its details.</summary>
    public async Task<UseCaseResult<OwnedRestaurantDetails>> UpdateAsync(
        int ownerId,
        int restaurantId,
        Action<Restaurant> transition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transition);

        var changed = await ChangeAsync(
            ownerId,
            restaurantId,
            restaurant =>
            {
                transition(restaurant);
                return restaurant;
            },
            cancellationToken);
        if (changed.IsFailure)
        {
            return UseCaseResult<OwnedRestaurantDetails>.Failure(changed.Error!);
        }

        var details = await _queries.GetOwnedRestaurantAsync(ownerId, restaurantId, cancellationToken);
        return details is null
            ? RestaurantNotFound<OwnedRestaurantDetails>()
            : UseCaseResult<OwnedRestaurantDetails>.Success(details);
    }

    /// <summary>Changes one product (the one <paramref name="transition"/> returns) and returns it.</summary>
    public async Task<UseCaseResult<OwnedProduct>> UpdateProductAsync(
        int ownerId,
        int restaurantId,
        Func<Restaurant, Product> transition,
        CancellationToken cancellationToken)
    {
        var changed = await ChangeAsync(ownerId, restaurantId, transition, cancellationToken);
        if (changed.IsFailure)
        {
            return UseCaseResult<OwnedProduct>.Failure(changed.Error!);
        }

        // Read after the save: a new product has its id only now, and the price is shown as it was stored.
        var product = await _queries.GetOwnedProductAsync(ownerId, restaurantId, changed.Value.Id, cancellationToken);
        return product is null
            ? UseCaseResult<OwnedProduct>.Failure(DomainExceptionMapper.Map(new ProductNotFoundException()))
            : UseCaseResult<OwnedProduct>.Success(product);
    }

    /// <summary>The ownership check, the transition and the save; returns what the transition returned.</summary>
    public async Task<UseCaseResult<T>> ChangeAsync<T>(
        int ownerId,
        int restaurantId,
        Func<Restaurant, T> transition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transition);

        var restaurant = restaurantId > 0
            ? await _restaurants.GetByIdWithProductsAsync(restaurantId, cancellationToken)
            : null;
        if (restaurant is null || restaurant.OwnerId != ownerId)
        {
            return RestaurantNotFound<T>();
        }

        T changed;
        try
        {
            changed = transition(restaurant);
        }
        catch (Exception exception) when (exception is DomainException or ArgumentException)
        {
            return UseCaseResult<T>.Failure(DomainExceptionMapper.Map(exception));
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return UseCaseResult<T>.Success(changed);
    }

    private static UseCaseResult<T> RestaurantNotFound<T>() =>
        UseCaseResult<T>.Failure(
            DomainExceptionMapper.NotFound(ApplicationErrorCodes.RestaurantNotFound, "Restaurant was not found."));
}
