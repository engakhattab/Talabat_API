using Talabat.Application.Catalog.Models;

namespace Talabat.Customer.API.Contracts.Catalog;

public sealed record RestaurantListResponse(
    IReadOnlyCollection<RestaurantSummaryDto> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>
/// One listed restaurant. <c>IsActive</c> actually means "open now" (name kept for contract stability).
/// <c>OpensAt</c>/<c>ClosesAt</c> are its daily Opening Hours in Cairo time; <c>ClosesAt</c> before <c>OpensAt</c>
/// crosses midnight. <c>OpenState</c> tells "opens at…" (<c>OutsideOpeningHours</c>) from "closed for now"
/// (<c>ClosedForNow</c>, a Paused restaurant whatever the hour). Phase 6b B1.
/// </summary>
public sealed record RestaurantSummaryDto(
    int Id,
    string Name,
    string Description,
    string? ImageUrl,
    bool IsActive,
    TimeOnly OpensAt,
    TimeOnly ClosesAt,
    RestaurantOpenState OpenState);
