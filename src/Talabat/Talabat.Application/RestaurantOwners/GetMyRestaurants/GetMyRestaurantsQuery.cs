namespace Talabat.Application.RestaurantOwners.GetMyRestaurants;

/// <param name="OwnerId">The calling Restaurant Owner: the token's subject, never a route value.</param>
public sealed record GetMyRestaurantsQuery(int OwnerId);
