namespace Talabat.Application.RestaurantOwners.GetOwnedProducts;

/// <param name="OwnerId">The calling Restaurant Owner: the token's subject, never a route value.</param>
public sealed record GetOwnedProductsQuery(int OwnerId, int RestaurantId);
