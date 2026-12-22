namespace Talabat.Application.RestaurantOwners.Queries;

/// <summary>The single daily range in Cairo time; it may cross midnight (<see cref="ClosesAt"/> before <see cref="OpensAt"/>).</summary>
public sealed record OwnedRestaurantOpeningHours(TimeOnly OpensAt, TimeOnly ClosesAt);

/// <summary>
/// One row of "my restaurants". <see cref="IsListed"/> is the Admin's decision; <see cref="IsPaused"/> is the owner's
/// (always false until T6 adds pausing); <see cref="IsOpen"/> is listed, within the opening hours and not paused, now.
/// </summary>
public sealed record OwnedRestaurantSummary(
    int Id,
    string Name,
    bool IsListed,
    bool IsPaused,
    bool IsOpen,
    OwnedRestaurantOpeningHours OpeningHours);

/// <summary>The restaurant's pickup address: read-only for the owner (name and address stay with the Admin).</summary>
public sealed record OwnedRestaurantPickupAddress(string Street, string City, string BuildingNumber, string? Floor);

public sealed record OwnedRestaurantDetails(
    int Id,
    string Name,
    string Description,
    bool IsListed,
    bool IsPaused,
    bool IsOpen,
    OwnedRestaurantOpeningHours OpeningHours,
    OwnedRestaurantPickupAddress PickupAddress);

/// <summary>One product of the owner's catalog. <see cref="ImageUrl"/> is the stored path (the owner cannot edit it).</summary>
public sealed record OwnedProduct(
    int Id,
    string Name,
    string Description,
    decimal Price,
    bool IsAvailable,
    string? ImageUrl);
