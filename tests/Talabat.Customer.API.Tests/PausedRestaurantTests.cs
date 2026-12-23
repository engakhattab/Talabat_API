using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Customer.API.Tests.Infrastructure;
using Xunit;

namespace Talabat.Customer.API.Tests;

/// <summary>
/// Spec 013 Seam 3, user stories 40–41, issue #75: what a Customer sees of a restaurant its owner paused. The Customer
/// contract does not change: the restaurant list keeps filtering on Listed only, and its <c>isActive</c> field already
/// means "open now" (see <c>RestaurantSummaryDto</c>), so a paused restaurant is listed with it false. Checkout refuses a
/// paused restaurant as closed; an unlisted one keeps its own <c>RestaurantInactive</c> code.
/// </summary>
public sealed class PausedRestaurantTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public PausedRestaurantTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Paused_restaurant_is_still_listed_but_not_open()
    {
        var (customerId, _) = _factory.CreateCustomerWithAddress();
        var (restaurantId, _) = _factory.CreateRestaurantAndCart(customerId, $"Paused Grill {Guid.NewGuid():N}");
        using var client = _factory.CreateClient();
        Assert.True((await FindListedAsync(client, restaurantId)).GetProperty("isActive").GetBoolean());

        _factory.PauseRestaurant(restaurantId);

        var listed = await FindListedAsync(client, restaurantId);
        Assert.False(listed.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Checkout_from_a_paused_restaurant_is_422_RestaurantClosed()
    {
        var (customerId, addressId) = _factory.CreateCustomerWithAddress();
        var (restaurantId, _) = _factory.CreateRestaurantAndCart(customerId, $"Paused Checkout {Guid.NewGuid():N}");
        _factory.PauseRestaurant(restaurantId);
        using var client = CreateCustomerClient(customerId);

        using var response = await client.PostAsJsonAsync("/api/me/checkout", new { DeliveryAddressId = addressId });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RestaurantClosed", problem.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Checkout_from_an_unlisted_paused_restaurant_keeps_422_RestaurantInactive()
    {
        var (customerId, addressId) = _factory.CreateCustomerWithAddress();
        var (restaurantId, _) = _factory.CreateRestaurantAndCart(customerId, $"Unlisted Checkout {Guid.NewGuid():N}");
        _factory.PauseRestaurant(restaurantId);
        _factory.UnlistRestaurant(restaurantId);
        using var client = CreateCustomerClient(customerId);

        using var response = await client.PostAsJsonAsync("/api/me/checkout", new { DeliveryAddressId = addressId });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RestaurantInactive", problem.GetProperty("errorCode").GetString());
    }

    private HttpClient CreateCustomerClient(int customerId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, customerId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "Customer");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "customer.api");
        return client;
    }

    private static async Task<JsonElement> FindListedAsync(HttpClient client, int restaurantId)
    {
        for (var page = 1; ; page++)
        {
            using var response = await client.GetAsync($"/api/catalog/restaurants?page={page}&pageSize=50");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var items = document.RootElement.GetProperty("items").EnumerateArray().ToList();
            var match = items.SingleOrDefault(item => item.GetProperty("id").GetInt32() == restaurantId);
            if (match.ValueKind != JsonValueKind.Undefined)
            {
                return match.Clone();
            }

            Assert.True(items.Count == 50, $"Restaurant {restaurantId} is not listed.");
        }
    }
}
