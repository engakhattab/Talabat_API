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
}
