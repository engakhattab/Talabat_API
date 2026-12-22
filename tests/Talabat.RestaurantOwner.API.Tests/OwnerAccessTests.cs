using System.Net;
using Talabat.Domain.Aggregates.Users;
using Talabat.RestaurantOwner.API.Tests.Infrastructure;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// Spec 013 "Access policy", user stories 2, 4 and 5: authenticated + <c>owner.api</c> scope + <c>RestaurantOwner</c>
/// role + the capability re-read from the database. Everything else is refused before any owner logic runs.
/// </summary>
public sealed class OwnerAccessTests : IClassFixture<OwnerWebApplicationFactory>
{
    private const string MyRestaurants = "/api/owner/restaurants";

    private readonly OwnerWebApplicationFactory _factory;

    public OwnerAccessTests(OwnerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Request_without_a_token_is_unauthorized()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(MyRestaurants);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Owner_with_the_stored_capability_is_allowed()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.GetAsync(MyRestaurants);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Owner_who_is_also_a_customer_is_allowed()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner | UserType.Customer);
        using var client = _factory.CreateAuthenticatedClient(ownerId, roles: "Customer,RestaurantOwner");

        using var response = await client.GetAsync(MyRestaurants);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("admin.api")]
    [InlineData("customer.api")]
    [InlineData("delivery.api")]
    [InlineData("")]
    public async Task Owner_token_without_the_owner_scope_is_forbidden(string scope)
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        using var client = _factory.CreateAuthenticatedClient(ownerId, scope: scope);

        using var response = await client.GetAsync(MyRestaurants);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("Customer", UserType.Customer)]
    [InlineData("DeliveryAgent", UserType.DeliveryAgent)]
    [InlineData("Admin", UserType.Admin)]
    public async Task Other_roles_are_forbidden_even_with_the_owner_scope(string role, UserType capability)
    {
        var userId = await _factory.CreateUserAsync(capability);
        using var client = _factory.CreateAuthenticatedClient(userId, roles: role);

        using var response = await client.GetAsync(MyRestaurants);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Owner_whose_capability_was_removed_in_the_database_is_forbidden()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner | UserType.Customer);
        await _factory.CreateRestaurantAsync(ownerId);
        await _factory.SetCapabilitiesAsync(ownerId, UserType.Customer);
        // The token still says RestaurantOwner: only the stored account decides.
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.GetAsync(MyRestaurants);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Removed_capability_also_closes_the_details_route()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId);
        await _factory.SetCapabilitiesAsync(ownerId, UserType.None);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.GetAsync($"{MyRestaurants}/{restaurantId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Owner_spa_origin_is_allowed_by_cors()
    {
        using var client = _factory.CreateClient();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, MyRestaurants);
        preflight.Headers.Add("Origin", "http://localhost:4500");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");

        using var response = await client.SendAsync(preflight);

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins),
            $"No CORS header; status {(int)response.StatusCode}.");
        Assert.Equal(["http://localhost:4500"], origins);
    }
}
