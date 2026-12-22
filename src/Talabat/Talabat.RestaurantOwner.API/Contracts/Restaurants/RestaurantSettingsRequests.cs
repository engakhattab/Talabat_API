using System.ComponentModel.DataAnnotations;

namespace Talabat.RestaurantOwner.API.Contracts.Restaurants;

/// <summary>
/// The single daily opening range in Cairo time (spec 013 Q15). Both times are required; <c>closesAt</c> before
/// <c>opensAt</c> crosses midnight; equal times are refused (400 InvalidOpeningHours).
/// </summary>
public sealed record UpdateOpeningHoursRequest(TimeOnly? OpensAt, TimeOnly? ClosesAt);

/// <summary>The restaurant's description, the only part of its profile the owner edits (spec 013 Q6).</summary>
public sealed record UpdateDescriptionRequest([Required, StringLength(1000)] string Description);
