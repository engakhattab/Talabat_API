using System.ComponentModel.DataAnnotations;

namespace Talabat.RestaurantOwner.API.Contracts.Products;

/// <summary>
/// The editable part of a product, for both adding and editing it. The limits are the stored ones; the smallest price
/// is one piastre.
/// </summary>
public sealed record ProductRequest(
    [Required, StringLength(200)] string Name,
    [Required, StringLength(1000)] string Description,
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    decimal Price);

/// <summary>
/// One product of the catalog. <c>isAvailable</c> false means it is shown on the menu but cannot be ordered.
/// <c>imageUrl</c> is the stored path, relative to the Customer API, or null; it is read-only.
/// </summary>
public sealed record ProductResponse(
    int Id,
    string Name,
    string Description,
    decimal Price,
    bool IsAvailable,
    string? ImageUrl);
