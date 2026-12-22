namespace Talabat.Application.RestaurantOwners.GetOwnedOrder;

/// <param name="OwnerId">The calling Restaurant Owner: the token's subject, never a route value.</param>
public sealed record GetOwnedOrderQuery(int OwnerId, int OrderId);
