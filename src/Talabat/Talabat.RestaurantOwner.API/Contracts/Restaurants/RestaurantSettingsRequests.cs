namespace Talabat.RestaurantOwner.API.Contracts.Restaurants;

/// <summary>
/// The single daily opening range in Cairo time (spec 013 Q15). Both times are required; <c>closesAt</c> before
/// <c>opensAt</c> crosses midnight; equal times are refused (400 InvalidOpeningHours).
/// </summary>
public sealed record UpdateOpeningHoursRequest(TimeOnly? OpensAt, TimeOnly? ClosesAt);
