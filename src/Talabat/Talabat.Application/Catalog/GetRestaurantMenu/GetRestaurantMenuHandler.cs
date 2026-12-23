using Talabat.Application.Abstractions;
using Talabat.Application.Catalog.Models;
using Talabat.Application.Common.Results;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.Catalog.GetRestaurantMenu;

public sealed class GetRestaurantMenuHandler
{
    private readonly IRestaurantRepository _restaurantRepository;
    private readonly IRestaurantLocalTimeProvider _restaurantLocalTimeProvider;
    private readonly IClock _clock;

    public GetRestaurantMenuHandler(
        IRestaurantRepository restaurantRepository,
        IRestaurantLocalTimeProvider restaurantLocalTimeProvider,
        IClock clock)
    {
        _restaurantRepository = restaurantRepository ?? throw new ArgumentNullException(nameof(restaurantRepository));
        _restaurantLocalTimeProvider = restaurantLocalTimeProvider ?? throw new ArgumentNullException(nameof(restaurantLocalTimeProvider));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<UseCaseResult<RestaurantMenu>> Handle(
        GetRestaurantMenuQuery query,
        CancellationToken cancellationToken = default)
    {
        var restaurant = await _restaurantRepository.GetByIdWithProductsAsync(
            query.RestaurantId,
            cancellationToken);

        if (restaurant is null)
        {
            return UseCaseResult<RestaurantMenu>.Failure(
                DomainExceptionMapper.NotFound(
                    ApplicationErrorCodes.RestaurantNotFound,
                    "Restaurant was not found."));
        }

        var products = restaurant.Products
            .OrderBy(product => product.Name, StringComparer.OrdinalIgnoreCase)
            .Select(product => new MenuProduct(
                product.Id,
                product.Name,
                product.Description,
                product.CurrentPrice,
                product.ImageUrl,
                product.IsAvailable))
            .ToList()
            .AsReadOnly();

        // The same clock and Cairo local time as the restaurant list and checkout, so the menu, the list and
        // checkout agree on "open now" (frontend spec 008, D10).
        var localTime = _restaurantLocalTimeProvider.GetLocalTime(restaurant, _clock.UtcNow);

        return UseCaseResult<RestaurantMenu>.Success(
            new RestaurantMenu(
                restaurant.Id,
                restaurant.Name,
                products,
                restaurant.Description,
                restaurant.ImageUrl,
                restaurant.IsOpenAt(localTime),
                restaurant.OpeningHours.Start,
                restaurant.OpeningHours.End,
                RestaurantOpening.StateAt(restaurant, localTime)));
    }
}
