using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Customer.API.Tests.Infrastructure;
using Talabat.Domain.ValueObjects;
using Xunit;

namespace Talabat.Customer.API.Tests;

/// <summary>
/// Spec 013 Seam 3, user stories 52–54, issue #76: what a Customer sees after the restaurant edits its catalog. A
/// Removed product leaves the menu and can no longer be ordered; the cart holding one stays readable, so the customer
/// can fix it; a new price applies at the next checkout. The Customer contract does not change.
/// </summary>
public sealed class CatalogEditingTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public CatalogEditingTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Removed_product_vanishes_from_the_menu_and_an_unavailable_one_stays()
    {
        var (_, _, restaurantId, productId, client) = Arrange();
        using var _1 = client;
        _factory.EditCatalog(restaurantId, r => r.AddProduct("Sold out for now", "Still shown.", new Money(20m), null, false));
        Assert.Equal(["Fixture Meal", "Sold out for now"], await ReadMenuNamesAsync(client, restaurantId));

        _factory.EditCatalog(restaurantId, r => r.RemoveProduct(productId));

        Assert.Equal(["Sold out for now"], await ReadMenuNamesAsync(client, restaurantId));
    }

    [Fact]
    public async Task Checkout_reports_a_removed_product_in_unavailableItems()
    {
        var (_, addressId, restaurantId, productId, client) = Arrange();
        using var _1 = client;
        _factory.EditCatalog(restaurantId, r => r.RemoveProduct(productId));

        using var response = await client.PostAsJsonAsync("/api/me/checkout", new { DeliveryAddressId = addressId });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var item = Assert.Single(body.GetProperty("unavailableItems").EnumerateArray());
        Assert.Equal(productId, item.GetProperty("productId").GetInt32());
        Assert.Equal("Fixture Meal", item.GetProperty("productName").GetString());
    }

    [Fact]
    public async Task Cart_with_a_removed_product_stays_readable_and_the_line_can_be_taken_out()
    {
        var (_, _, restaurantId, productId, client) = Arrange();
        using var _1 = client;
        _factory.EditCatalog(restaurantId, r => r.RemoveProduct(productId));

        using var cart = await client.GetAsync("/api/me/cart");
        using var removed = await client.DeleteAsync($"/api/me/cart/items/{productId}");

        Assert.Equal(HttpStatusCode.OK, cart.StatusCode);
        var line = Assert.Single((await cart.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        Assert.Equal(productId, line.GetProperty("productId").GetInt32());
        Assert.Equal(60m, line.GetProperty("unitPrice").GetProperty("amount").GetDecimal());
        Assert.True(removed.IsSuccessStatusCode, $"{(int)removed.StatusCode}");
        using var after = await client.GetAsync("/api/me/cart");
        Assert.Empty((await after.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Removed_product_cannot_be_added_to_a_cart()
    {
        var (_, _, restaurantId, productId, client) = Arrange();
        using var _1 = client;
        _factory.EditCatalog(restaurantId, r => r.RemoveProduct(productId));

        using var response = await client.PostAsJsonAsync(
            "/api/me/cart/items", new { RestaurantId = restaurantId, ProductId = productId, Quantity = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ProductNotFound", problem.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Edited_price_is_shown_in_the_cart_and_charged_at_the_next_checkout()
    {
        var (_, addressId, restaurantId, productId, client) = Arrange();
        using var _1 = client;
        _factory.EditCatalog(
            restaurantId, r => r.UpdateProduct(productId, "Fixture Meal", "Dearer now.", new Money(72.5m)));

        using var cart = await client.GetAsync("/api/me/cart");
        using var checkout = await client.PostAsJsonAsync("/api/me/checkout", new { DeliveryAddressId = addressId });

        var cartBody = await cart.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(72.5m, cartBody.GetProperty("total").GetProperty("amount").GetDecimal());
        Assert.True(checkout.IsSuccessStatusCode, await checkout.Content.ReadAsStringAsync());
        var orderId = (await checkout.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetInt32();
        using var order = await client.GetAsync($"/api/me/orders/{orderId}");
        var line = Assert.Single((await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        Assert.Equal(72.5m, line.GetProperty("unitPrice").GetProperty("amount").GetDecimal());
    }

    private (int CustomerId, int AddressId, int RestaurantId, int ProductId, HttpClient Client) Arrange()
    {
        var (customerId, addressId) = _factory.CreateCustomerWithAddress();
        var (restaurantId, productId) = _factory.CreateRestaurantAndCart(customerId, $"Catalog Kitchen {Guid.NewGuid():N}");
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, customerId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "Customer");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "customer.api");
        return (customerId, addressId, restaurantId, productId, client);
    }

    private static async Task<List<string?>> ReadMenuNamesAsync(HttpClient client, int restaurantId)
    {
        using var response = await client.GetAsync($"/api/catalog/restaurants/{restaurantId}/menu");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("products").EnumerateArray().Select(p => p.GetProperty("name").GetString()).ToList();
    }
}
