using Talabat.Domain.Aggregates.Catalog;

namespace Talabat.Application.Catalog.Models;

/// <summary>Turns a restaurant and its local time into the <see cref="RestaurantOpenState"/> customers see.</summary>
public static class RestaurantOpening
{
    /// <summary>
    /// <see cref="RestaurantOpenState.Open"/> exactly when <see cref="Restaurant.IsOpenAt"/> is true, so the "Open"
    /// rule lives only in the aggregate and <c>isOpen</c> and <c>openState</c> can never disagree. A closed restaurant
    /// that is Paused (or no longer Listed) is <see cref="RestaurantOpenState.ClosedForNow"/> even outside its hours, so
    /// the app never promises an opening time it may not keep; otherwise it is outside its Opening Hours.
    /// </summary>
    public static RestaurantOpenState StateAt(Restaurant restaurant, TimeOnly localTime)
    {
        ArgumentNullException.ThrowIfNull(restaurant);

        if (restaurant.IsOpenAt(localTime))
        {
            return RestaurantOpenState.Open;
        }

        return !restaurant.IsActive || restaurant.IsPaused
            ? RestaurantOpenState.ClosedForNow
            : RestaurantOpenState.OutsideOpeningHours;
    }
}
