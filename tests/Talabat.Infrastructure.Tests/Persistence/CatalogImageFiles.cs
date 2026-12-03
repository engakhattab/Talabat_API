namespace Talabat.Infrastructure.Tests.Persistence;

/// <summary>
/// Locates the catalog images the Customer API serves and their credits file, from the source tree.
/// </summary>
internal static class CatalogImageFiles
{
    public const string UrlPrefix = "/images/catalog/";

    public static string CustomerApiDirectory { get; } = FindCustomerApiDirectory();

    public static string WebRoot => Path.Combine(CustomerApiDirectory, "wwwroot");

    public static string CatalogDirectory => Path.Combine(WebRoot, "images", "catalog");

    public static string CreditsFile => Path.Combine(CustomerApiDirectory, "IMAGE-CREDITS.md");

    /// <summary>Maps a stored relative image URL (<c>/images/catalog/...</c>) to its file under wwwroot.</summary>
    public static string PathOf(string relativeUrl) =>
        Path.Combine(WebRoot, relativeUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

    private static string FindCustomerApiDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Talabat", "Talabat.API");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find src/Talabat/Talabat.API above the test output.");
    }
}
