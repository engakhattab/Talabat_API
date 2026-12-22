namespace Talabat.Application.RestaurantOwners.GetMyRestaurant;

/// <param name="OwnerId">The calling Restaurant Owner: the token's subject, never a route value.</param>
public sealed record GetMyRestaurantQuery(int OwnerId, int RestaurantId);
