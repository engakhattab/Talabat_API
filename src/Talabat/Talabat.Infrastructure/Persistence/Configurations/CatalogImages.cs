namespace Talabat.Infrastructure.Persistence.Configurations;

/// <summary>
/// Relative paths of the catalog photos the Customer API serves from <c>wwwroot/images/catalog</c>.
/// The database stores these paths; the Customer API turns them into absolute URLs (design D6).
/// Every file is credited in <c>src/Talabat/Talabat.API/IMAGE-CREDITS.md</c>.
/// </summary>
internal static class CatalogImages
{
    public const string CairoGrill = "/images/catalog/restaurants/cairo-grill.webp";
    public const string NilePizza = "/images/catalog/restaurants/nile-pizza.webp";

    public const string MixedGrillPlate = "/images/catalog/products/mixed-grill-plate.webp";
    public const string ChickenShawarma = "/images/catalog/products/chicken-shawarma.webp";
    public const string MargheritaPizza = "/images/catalog/products/margherita-pizza.webp";
    public const string BakedPenne = "/images/catalog/products/baked-penne.webp";
}
