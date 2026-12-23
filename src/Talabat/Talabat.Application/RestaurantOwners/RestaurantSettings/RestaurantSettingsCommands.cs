namespace Talabat.Application.RestaurantOwners.RestaurantSettings;

// The owner's restaurant settings commands (spec 013, user stories 33-39 and 42). OwnerId is the calling Restaurant Owner:
// the token's subject, never a route value.

public sealed record PauseRestaurantCommand(int OwnerId, int RestaurantId);

public sealed record ResumeRestaurantCommand(int OwnerId, int RestaurantId);

/// <param name="OpensAt">Cairo time. Required; null is refused as InvalidOpeningHours.</param>
/// <param name="ClosesAt">Cairo time, required; before <paramref name="OpensAt"/> means the range crosses midnight.</param>
public sealed record UpdateOpeningHoursCommand(int OwnerId, int RestaurantId, TimeOnly? OpensAt, TimeOnly? ClosesAt);

public sealed record UpdateDescriptionCommand(int OwnerId, int RestaurantId, string Description);
