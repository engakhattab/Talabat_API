using Microsoft.EntityFrameworkCore;

namespace Talabat.Infrastructure.Tests.Persistence;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class CatalogImageSeedTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public CatalogImageSeedTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Every_seeded_restaurant_and_product_has_an_image_that_exists_on_disk()
    {
        var imageUrls = await SeededImageUrlsAsync();

        Assert.NotEmpty(imageUrls);
        foreach (var (owner, imageUrl) in imageUrls)
        {
            Assert.False(string.IsNullOrWhiteSpace(imageUrl), $"{owner} has no image.");
            Assert.StartsWith(CatalogImageFiles.UrlPrefix, imageUrl, StringComparison.Ordinal);
            Assert.True(
                File.Exists(CatalogImageFiles.PathOf(imageUrl!)),
                $"{owner} points at {imageUrl}, which does not exist under wwwroot.");
        }
    }

    [Fact]
    public async Task Every_catalog_image_is_listed_in_image_credits()
    {
        Assert.True(File.Exists(CatalogImageFiles.CreditsFile), "IMAGE-CREDITS.md is missing.");
        var creditRows = File.ReadAllLines(CatalogImageFiles.CreditsFile)
            .Where(line => line.TrimStart().StartsWith('|'))
            .ToList();

        var filesOnDisk = Directory.Exists(CatalogImageFiles.CatalogDirectory)
            ? Directory.EnumerateFiles(CatalogImageFiles.CatalogDirectory, "*", SearchOption.AllDirectories)
                .Select(file => CatalogImageFiles.UrlPrefix + Path.GetRelativePath(
                    CatalogImageFiles.CatalogDirectory, file).Replace(Path.DirectorySeparatorChar, '/'))
            : [];
        var seededUrls = (await SeededImageUrlsAsync())
            .Select(item => item.ImageUrl)
            .OfType<string>();

        var imageUrls = filesOnDisk.Concat(seededUrls).Distinct().ToList();
        Assert.NotEmpty(imageUrls);
        foreach (var imageUrl in imageUrls)
        {
            var row = creditRows.SingleOrDefault(line => line.Contains($"`{imageUrl}`", StringComparison.Ordinal));
            Assert.True(row is not null, $"{imageUrl} is not listed in IMAGE-CREDITS.md.");
            Assert.True(
                row!.Contains("CC0", StringComparison.Ordinal)
                    || row.Contains("Public Domain", StringComparison.OrdinalIgnoreCase),
                $"{imageUrl} is not credited as CC0 or Public Domain.");
            Assert.Contains("https://", row, StringComparison.Ordinal);
        }
    }

    private async Task<IReadOnlyList<(string Owner, string? ImageUrl)>> SeededImageUrlsAsync()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var dbContext = database.CreateContext();

        var restaurants = await dbContext.Restaurants
            .IgnoreQueryFilters()
            .Select(restaurant => new { restaurant.Id, restaurant.ImageUrl })
            .ToListAsync();
        var products = await dbContext.Products
            .IgnoreQueryFilters()
            .Select(product => new { product.Id, product.ImageUrl })
            .ToListAsync();

        return restaurants.Select(item => ($"Restaurant {item.Id}", item.ImageUrl))
            .Concat(products.Select(item => ($"Product {item.Id}", item.ImageUrl)))
            .ToList();
    }
}
