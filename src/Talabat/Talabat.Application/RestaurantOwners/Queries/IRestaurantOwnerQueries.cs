using Talabat.Application.Common.Paging;

namespace Talabat.Application.RestaurantOwners.Queries;

/// <summary>
/// The Restaurant Owner's read side (spec 013 "Application", blueprint D9). Every read is scoped to the restaurants the
/// owner owns: a restaurant of another owner is indistinguishable from a missing one. Implementations project straight
/// from the database without tracking; they never return aggregates and never write.
/// </summary>
public interface IRestaurantOwnerQueries
{
    /// <summary>The restaurants <paramref name="ownerId"/> owns, by name; empty when they own none.</summary>
    Task<IReadOnlyList<OwnedRestaurantSummary>> GetOwnedRestaurantsAsync(
        int ownerId,
        CancellationToken cancellationToken = default);

    /// <summary>One restaurant's details, or null when it does not exist or <paramref name="ownerId"/> does not own it.</summary>
    Task<OwnedRestaurantDetails?> GetOwnedRestaurantAsync(
        int ownerId,
        int restaurantId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The catalog of one owned restaurant by name, unavailable products included and Removed ones not; null when the
    /// restaurant does not exist or is not owned by <paramref name="ownerId"/>.
    /// </summary>
    Task<IReadOnlyList<OwnedProduct>?> GetOwnedProductsAsync(
        int ownerId,
        int restaurantId,
        CancellationToken cancellationToken = default);

    /// <summary>One product of an owned restaurant's catalog; null when it is missing, Removed or not theirs.</summary>
    Task<OwnedProduct?> GetOwnedProductAsync(
        int ownerId,
        int restaurantId,
        int productId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The active board of one owned restaurant (fulfillment AwaitingRestaurant, Accepted, Preparing or
    /// ReadyForPickup), oldest first, not paged; null when the restaurant does not exist or is not owned by
    /// <paramref name="ownerId"/>.
    /// </summary>
    Task<IReadOnlyList<OwnerOrder>?> GetActiveOrdersAsync(
        int ownerId,
        int restaurantId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The history of one owned restaurant (fulfillment HandedOver, Rejected or Cancelled), newest first, paged in
    /// SQL with the real total; null when the restaurant does not exist or is not owned by <paramref name="ownerId"/>.
    /// </summary>
    Task<PagedResult<OwnerOrder>?> GetOrderHistoryAsync(
        int ownerId,
        int restaurantId,
        PageRequest page,
        CancellationToken cancellationToken = default);

    /// <summary>One order of any restaurant <paramref name="ownerId"/> owns, or null when it does not exist or is not theirs.</summary>
    Task<OwnerOrder?> GetOwnedOrderAsync(
        int ownerId,
        int orderId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The restaurant of order <paramref name="orderId"/> when <paramref name="ownerId"/> owns that restaurant; null when
    /// the order does not exist or is not theirs. The owner order commands' ownership check (spec 013, Q11).
    /// </summary>
    Task<int?> GetOwnedOrderRestaurantIdAsync(
        int ownerId,
        int orderId,
        CancellationToken cancellationToken = default);
}
