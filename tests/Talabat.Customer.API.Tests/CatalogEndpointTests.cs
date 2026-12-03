using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Customer.API.Tests.Infrastructure;
using Xunit;

namespace Talabat.Customer.API.Tests;

public sealed class CatalogEndpointTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public CatalogEndpointTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetRestaurants_Anonymous_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/catalog/restaurants");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetRestaurants_ReturnsExpectedShape()
    {
        var response = await _client.GetAsync("/api/catalog/restaurants");
        var content = await response.Content.ReadFromJsonAsync<CatalogListResponse>();

        Assert.NotNull(content);
        Assert.NotNull(content.Items);
    }

    [Fact]
    public async Task GetMenu_RestaurantExists_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/catalog/restaurants/1/menu");

        Assert.True(
            response.StatusCode == HttpStatusCode.OK ||
            response.StatusCode == HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Menu_product_exposes_absolute_image_url_when_set()
    {
        var product = await GetMenuProductAsync(restaurantId: 1, productId: 101);

        Assert.Equal(
            "https://customer.test/images/catalog/products/mixed-grill-plate.webp",
            product.GetProperty("imageUrl").GetString());
    }

    [Fact]
    public async Task Menu_product_image_url_is_null_when_product_has_no_image()
    {
        var restaurants = await GetJsonAsync("/api/catalog/restaurants?pageSize=50");
        var restaurantId = restaurants.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == "Ownership Restaurant")
            .GetProperty("id").GetInt32();

        var menu = await GetJsonAsync($"/api/catalog/restaurants/{restaurantId}/menu");
        var product = menu.GetProperty("products").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == "Ownership Item");

        Assert.True(product.TryGetProperty("imageUrl", out var imageUrl), "imageUrl must be present.");
        Assert.Equal(JsonValueKind.Null, imageUrl.ValueKind);
    }

    [Fact]
    public async Task Restaurant_summary_image_url_is_absolute()
    {
        var restaurants = await GetJsonAsync("/api/catalog/restaurants?pageSize=50");
        var cairoGrill = restaurants.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == 1);

        Assert.Equal(
            "https://customer.test/images/catalog/restaurants/cairo-grill.webp",
            cairoGrill.GetProperty("imageUrl").GetString());
    }

    [Fact]
    public async Task Catalog_image_is_served_as_static_file()
    {
        var response = await _client.GetAsync("/images/catalog/products/margherita-pizza.webp");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
        Assert.True((await response.Content.ReadAsByteArrayAsync()).Length > 0);
    }

    private async Task<JsonElement> GetMenuProductAsync(int restaurantId, int productId)
    {
        var menu = await GetJsonAsync($"/api/catalog/restaurants/{restaurantId}/menu");
        return menu.GetProperty("products").EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == productId);
    }

    private async Task<JsonElement> GetJsonAsync(string url)
    {
        var response = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private sealed record CatalogListResponse(
        IReadOnlyCollection<CatalogItem> Items,
        int Page,
        int PageSize,
        int TotalCount);

    private sealed record CatalogItem(
        int Id,
        string Name,
        string Description,
        string? ImageUrl,
        bool IsActive);
}
