namespace Talabat.Application.Catalog.Models;

public sealed record RestaurantMenu(
    int RestaurantId,
    string RestaurantName,
    IReadOnlyCollection<MenuProduct> Products,
    string Description,
    string? ImageUrl,
    bool IsOpen,
    TimeOnly OpensAt,
    TimeOnly ClosesAt,
    RestaurantOpenState OpenState);
