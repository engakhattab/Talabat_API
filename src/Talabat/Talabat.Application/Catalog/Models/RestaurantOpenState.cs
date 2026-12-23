using System.Text.Json.Serialization;

namespace Talabat.Application.Catalog.Models;

/// <summary>
/// Why a restaurant can or cannot take an order now, as a Customer sees it (Phase 6b B1; frontend spec 008, D4).
/// <see cref="OutsideOpeningHours"/> lets the app say when it opens; <see cref="ClosedForNow"/> promises no time.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RestaurantOpenState
{
    /// <summary>Listed, not Paused and within its Opening Hours: it takes orders.</summary>
    Open = 1,

    /// <summary>Listed and not Paused, but outside its Opening Hours: it opens again at its opening time.</summary>
    OutsideOpeningHours = 2,

    /// <summary>Paused by its owner (or no longer Listed), whatever the hour: no opening time is promised.</summary>
    ClosedForNow = 3
}
