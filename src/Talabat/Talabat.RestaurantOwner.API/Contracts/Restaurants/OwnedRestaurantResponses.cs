namespace Talabat.RestaurantOwner.API.Contracts.Restaurants;

/// <summary>The single daily opening range in Cairo time; <c>closesAt</c> before <c>opensAt</c> means it crosses midnight.</summary>
public sealed record OpeningHoursResponse(TimeOnly OpensAt, TimeOnly ClosesAt);

/// <summary>
/// One of the caller's restaurants. <c>isListed</c> is the platform's decision (Admin only); <c>isPaused</c> is the
/// owner's; <c>isOpen</c> means customers can order right now (listed, within the opening hours and not paused).
/// </summary>
public sealed record OwnedRestaurantResponse(
    int Id,
    string Name,
    bool IsListed,
    bool IsPaused,
    bool IsOpen,
    OpeningHoursResponse OpeningHours);

/// <summary>The restaurant's pickup address; read-only for the owner.</summary>
public sealed record PickupAddressResponse(string Street, string City, string BuildingNumber, string? Floor);

public sealed record OwnedRestaurantDetailsResponse(
    int Id,
    string Name,
    string Description,
    bool IsListed,
    bool IsPaused,
    bool IsOpen,
    OpeningHoursResponse OpeningHours,
    PickupAddressResponse PickupAddress);
