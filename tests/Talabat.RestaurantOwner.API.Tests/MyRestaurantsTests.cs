using System.Net;
using System.Text.Json;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.RestaurantOwner.API.Tests.Infrastructure;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// Spec 013 "Application" reads My restaurants and Restaurant details, user stories 7–12. The clock is fixed at 12:00
/// Cairo time (see <see cref="OwnerWebApplicationFactory.FixedUtcNow"/>).
/// </summary>
public sealed class MyRestaurantsTests : IClassFixture<OwnerWebApplicationFactory>
{
    private readonly OwnerWebApplicationFactory _factory;

    public MyRestaurantsTests(OwnerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Owner_of_no_restaurant_gets_an_empty_list()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.GetAsync("/api/owner/restaurants");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Array, body.RootElement.ValueKind);
        Assert.Equal(0, body.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Owner_sees_only_their_own_restaurants_ordered_by_name()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var otherOwnerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var zeta = await _factory.CreateRestaurantAsync(ownerId, name: $"Zeta {Guid.NewGuid():N}");
        var alpha = await _factory.CreateRestaurantAsync(ownerId, name: $"Alpha {Guid.NewGuid():N}");
        await _factory.CreateRestaurantAsync(otherOwnerId);
        await _factory.CreateRestaurantAsync(ownerId: null);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, "/api/owner/restaurants");

        var ids = body.RootElement.EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).ToArray();
        Assert.Equal([alpha, zeta], ids);
    }

    [Fact]
    public async Task Seeded_restaurants_without_an_owner_are_never_listed()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        await _factory.CreateRestaurantAsync(ownerId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, "/api/owner/restaurants");

        var ids = body.RootElement.EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).ToArray();
        Assert.DoesNotContain(1, ids);
        Assert.DoesNotContain(2, ids);
    }

    [Fact]
    public async Task Listed_restaurant_within_its_opening_hours_is_open_and_not_paused()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var name = $"Open {Guid.NewGuid():N}";
        var restaurantId = await _factory.CreateRestaurantAsync(
            ownerId, name: name, opensAt: new TimeOnly(9, 0), closesAt: new TimeOnly(23, 30));
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, "/api/owner/restaurants");

        var restaurant = Assert.Single(body.RootElement.EnumerateArray());
        Assert.Equal(restaurantId, restaurant.GetProperty("id").GetInt32());
        Assert.Equal(name, restaurant.GetProperty("name").GetString());
        Assert.True(restaurant.GetProperty("isListed").GetBoolean());
        Assert.False(restaurant.GetProperty("isPaused").GetBoolean());
        Assert.True(restaurant.GetProperty("isOpen").GetBoolean());
        var hours = restaurant.GetProperty("openingHours");
        Assert.Equal("09:00:00", hours.GetProperty("opensAt").GetString());
        Assert.Equal("23:30:00", hours.GetProperty("closesAt").GetString());
    }

    [Fact]
    public async Task Restaurant_outside_its_opening_hours_is_not_open()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        await _factory.CreateRestaurantAsync(ownerId, opensAt: new TimeOnly(18, 0), closesAt: new TimeOnly(2, 0));
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, "/api/owner/restaurants");

        var restaurant = Assert.Single(body.RootElement.EnumerateArray());
        Assert.False(restaurant.GetProperty("isOpen").GetBoolean());
        Assert.Equal("18:00:00", restaurant.GetProperty("openingHours").GetProperty("opensAt").GetString());
        Assert.Equal("02:00:00", restaurant.GetProperty("openingHours").GetProperty("closesAt").GetString());
    }

    [Fact]
    public async Task Unlisted_restaurant_is_still_shown_to_its_owner_but_never_open()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId, listed: false);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, "/api/owner/restaurants");

        var restaurant = Assert.Single(body.RootElement.EnumerateArray());
        Assert.Equal(restaurantId, restaurant.GetProperty("id").GetInt32());
        Assert.False(restaurant.GetProperty("isListed").GetBoolean());
        Assert.False(restaurant.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Details_of_an_owned_restaurant_add_the_description_and_pickup_address()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var name = $"Details {Guid.NewGuid():N}";
        var restaurantId = await _factory.CreateRestaurantAsync(
            ownerId,
            name: name,
            listed: false,
            opensAt: new TimeOnly(10, 0),
            closesAt: new TimeOnly(22, 0),
            description: "Charcoal grills since 1990.",
            pickupAddress: new Address("12 Tahrir Street", "Cairo", "7B", "3"));
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var body = await GetJsonAsync(client, $"/api/owner/restaurants/{restaurantId}");

        var restaurant = body.RootElement;
        Assert.Equal(restaurantId, restaurant.GetProperty("id").GetInt32());
        Assert.Equal(name, restaurant.GetProperty("name").GetString());
        Assert.Equal("Charcoal grills since 1990.", restaurant.GetProperty("description").GetString());
        Assert.False(restaurant.GetProperty("isListed").GetBoolean());
        Assert.False(restaurant.GetProperty("isPaused").GetBoolean());
        Assert.False(restaurant.GetProperty("isOpen").GetBoolean());
        Assert.Equal("10:00:00", restaurant.GetProperty("openingHours").GetProperty("opensAt").GetString());
        Assert.Equal("22:00:00", restaurant.GetProperty("openingHours").GetProperty("closesAt").GetString());
        var address = restaurant.GetProperty("pickupAddress");
        Assert.Equal("12 Tahrir Street", address.GetProperty("street").GetString());
        Assert.Equal("Cairo", address.GetProperty("city").GetString());
        Assert.Equal("7B", address.GetProperty("buildingNumber").GetString());
    }

    [Fact]
    public async Task Details_of_another_owners_restaurant_and_of_a_missing_one_are_the_same_404()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var otherOwnerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var foreignId = await _factory.CreateRestaurantAsync(otherOwnerId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var foreign = await client.GetAsync($"/api/owner/restaurants/{foreignId}");
        using var missing = await client.GetAsync("/api/owner/restaurants/2147483647");

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var foreignBody = JsonDocument.Parse(await foreign.Content.ReadAsStringAsync());
        using var missingBody = JsonDocument.Parse(await missing.Content.ReadAsStringAsync());
        Assert.Equal("RestaurantNotFound", foreignBody.RootElement.GetProperty("errorCode").GetString());
        foreach (var member in new[] { "status", "title", "detail", "errorCode" })
        {
            Assert.Equal(
                missingBody.RootElement.GetProperty(member).ToString(),
                foreignBody.RootElement.GetProperty(member).ToString());
        }
    }

    [Fact]
    public async Task Details_of_an_unowned_seeded_restaurant_are_not_found()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.GetAsync("/api/owner/restaurants/1");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path}: {(int)response.StatusCode} {content}");
        return JsonDocument.Parse(content);
    }
}
