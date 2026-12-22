namespace Talabat.Application.RestaurantOwners.GetActiveOrders;

/// <param name="OwnerId">The calling Restaurant Owner: the token's subject, never a route value.</param>
public sealed record GetActiveOrdersQuery(int OwnerId, int RestaurantId);
