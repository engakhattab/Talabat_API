namespace Talabat.Application.RestaurantOwners.GetRestaurantOrderHistory;

/// <param name="OwnerId">The calling Restaurant Owner: the token's subject, never a route value.</param>
/// <param name="Page">Raw from the client; clamped by <see cref="Common.Paging.PageRequest"/>.</param>
/// <param name="PageSize">Raw from the client; clamped by <see cref="Common.Paging.PageRequest"/>.</param>
public sealed record GetRestaurantOrderHistoryQuery(int OwnerId, int RestaurantId, int Page, int PageSize);
