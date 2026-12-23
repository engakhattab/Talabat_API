using Talabat.Application.Catalog.Models;
using Talabat.Customer.API.Contracts.Common;

namespace Talabat.Customer.API.Contracts.Catalog;

/// <summary>
/// A restaurant's menu, with what the kitchen page shows about the restaurant itself (Phase 6b B1; spec 008 D4, D5,
/// D10): its description, its photo (<c>null</c> when it has none), whether it is open now, its Opening Hours in
/// Cairo time and its <c>OpenState</c>.
/// </summary>
public sealed record MenuResponse(
    int RestaurantId,
    string RestaurantName,
    IReadOnlyCollection<MenuProductDto> Products,
    string Description,
    string? ImageUrl,
    bool IsOpen,
    TimeOnly OpensAt,
    TimeOnly ClosesAt,
    RestaurantOpenState OpenState);

public sealed record MenuProductDto(
    int Id,
    string Name,
    string Description,
    string? ImageUrl,
    MoneyDto Price,
    bool IsAvailable);
