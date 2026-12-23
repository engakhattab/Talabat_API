using Talabat.Domain.Aggregates.Catalog;

namespace Talabat.Application.Catalog.Models;

/// <summary>Turns a restaurant and its local time into the <see cref="RestaurantOpenState"/> customers see.</summary>
public static class RestaurantOpening
{
    /// <summary>
    /// A Paused (or unlisted) restaurant is <see cref="RestaurantOpenState.ClosedForNow"/> even outside its hours, so
    /// the app never promises an opening time it may not keep. Agrees with <see cref="Restaurant.IsOpenAt"/>: the state
    /// is <see cref="RestaurantOpenState.Open"/> exactly when that is true.
    /// </summary>
    public static RestaurantOpenState StateAt(Restaurant restaurant, TimeOnly localTime)
    {
        ArgumentNullException.ThrowIfNull(restaurant);

        if (!restaurant.IsActive || restaurant.IsPaused)
        {
            return RestaurantOpenState.ClosedForNow;
        }

        return restaurant.OpeningHours.Contains(localTime)
            ? RestaurantOpenState.Open
            : RestaurantOpenState.OutsideOpeningHours;
    }
}
