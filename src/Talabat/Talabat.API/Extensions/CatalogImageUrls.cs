namespace Talabat.Customer.API.Extensions;

/// <summary>
/// Turns the relative catalog image paths stored in the database (<c>/images/catalog/...</c>) into absolute URLs
/// on the Customer API's configured public origin (design D6: the frontend never builds image URLs).
/// </summary>
public sealed class CatalogImageUrls
{
    public const string PublicOriginKey = "PublicOrigin";

    private readonly Uri _publicOrigin;

    public CatalogImageUrls(IConfiguration configuration)
    {
        var configured = configuration[PublicOriginKey];
        if (!Uri.TryCreate(configured, UriKind.Absolute, out var origin)
            || (origin.Scheme != Uri.UriSchemeHttps && origin.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException(
                $"Configuration '{PublicOriginKey}' must be the Customer API's absolute http(s) origin; got '{configured}'.");
        }

        _publicOrigin = origin;
    }

    /// <summary>Returns the absolute URL for a stored image path, or <c>null</c> when there is no image.</summary>
    public string? ToAbsolute(string? storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return null;
        }

        if (Uri.TryCreate(storedPath, UriKind.Absolute, out var absolute)
            && (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp))
        {
            return absolute.ToString();
        }

        return new Uri(_publicOrigin, storedPath).ToString();
    }
}
