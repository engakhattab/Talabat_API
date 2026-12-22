using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Customer.API.Tests.Infrastructure;
using Xunit;

namespace Talabat.Customer.API.Tests;

public sealed class AddressEndpointTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public AddressEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", "test-token");
        _client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "Customer");
        _client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "customer.api");
    }

    [Fact]
    public async Task AddAddress_Authenticated_ReturnsOkOrConflict()
    {
        var request = new
        {
            Street = "123 Main St",
            City = "Cairo",
            BuildingNumber = "42",
            Floor = (string?)null,
            MakeDefault = false
        };
        var response = await _client.PostAsJsonAsync("/api/me/addresses", request);

        Assert.True(
            response.StatusCode == HttpStatusCode.OK ||
            response.StatusCode == HttpStatusCode.Created ||
            response.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task RemoveAddress_Authenticated_ReturnsOkOrNotFound()
    {
        var response = await _client.DeleteAsync("/api/me/addresses/1");

        Assert.True(
            response.StatusCode == HttpStatusCode.NoContent ||
            response.StatusCode == HttpStatusCode.NotFound ||
            response.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task SetDefaultAddress_Authenticated_ReturnsOkOrNotFound()
    {
        var response = await _client.PutAsJsonAsync("/api/me/addresses/1/default", new { });

        Assert.True(
            response.StatusCode == HttpStatusCode.OK ||
            response.StatusCode == HttpStatusCode.NotFound ||
            response.StatusCode == HttpStatusCode.Conflict);
    }

    // Issue #85: checkout selects the address this response names, so it must be the new one.
    [Fact]
    public async Task Adding_a_default_address_returns_the_new_address_when_another_is_saved()
    {
        var (customerId, savedAddressId) = _factory.CreateCustomerWithAddress();
        var client = CreateCustomerClient(customerId);

        var returned = await AddAddressAsync(client, "85 New Home Street", "85", floor: "3", makeDefault: true);

        Assert.NotEqual(savedAddressId, returned.GetProperty("id").GetInt32());
        AssertAddress(returned, "85 New Home Street", "85", floor: "3", isDefault: true);
        await AssertIsTheSavedAddressAsync(client, returned);
    }

    [Fact]
    public async Task Adding_a_non_default_address_returns_the_new_address_when_another_is_saved()
    {
        var (customerId, savedAddressId) = _factory.CreateCustomerWithAddress();
        var client = CreateCustomerClient(customerId);

        var returned = await AddAddressAsync(client, "85 Office Street", "86", floor: null, makeDefault: false);

        Assert.NotEqual(savedAddressId, returned.GetProperty("id").GetInt32());
        AssertAddress(returned, "85 Office Street", "86", floor: null, isDefault: false);
        await AssertIsTheSavedAddressAsync(client, returned);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Adding_a_first_address_returns_it(bool makeDefault)
    {
        var client = CreateCustomerClient(_factory.CreateUserWithoutProfile());
        var profile = await client.PostAsJsonAsync(
            "/api/me/profile",
            new { FullName = "First Address Customer", Age = 30, PhoneNumber = (string?)null });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);

        var returned = await AddAddressAsync(client, "1 First Street", "1", floor: "2", makeDefault);

        AssertAddress(returned, "1 First Street", "1", floor: "2", isDefault: makeDefault);
        await AssertIsTheSavedAddressAsync(client, returned);
    }

    private HttpClient CreateCustomerClient(int customerId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "Customer");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "customer.api");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, customerId.ToString());
        return client;
    }

    private static async Task<JsonElement> AddAddressAsync(
        HttpClient client,
        string street,
        string buildingNumber,
        string? floor,
        bool makeDefault)
    {
        var response = await client.PostAsJsonAsync(
            "/api/me/addresses",
            new { Street = street, City = "Cairo", BuildingNumber = buildingNumber, Floor = floor, MakeDefault = makeDefault });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static void AssertAddress(
        JsonElement address,
        string street,
        string buildingNumber,
        string? floor,
        bool isDefault)
    {
        Assert.Equal(street, address.GetProperty("street").GetString());
        Assert.Equal("Cairo", address.GetProperty("city").GetString());
        Assert.Equal(buildingNumber, address.GetProperty("buildingNumber").GetString());
        Assert.Equal(floor, address.GetProperty("floor").GetString());
        Assert.Equal(isDefault, address.GetProperty("isDefault").GetBoolean());
    }

    /// <summary>The returned id is the one the customer's profile lists for that street.</summary>
    private static async Task AssertIsTheSavedAddressAsync(HttpClient client, JsonElement returned)
    {
        var profile = await client.GetFromJsonAsync<JsonElement>("/api/me/profile");
        var street = returned.GetProperty("street").GetString();
        var saved = Assert.Single(
            profile.GetProperty("addresses").EnumerateArray(),
            address => address.GetProperty("street").GetString() == street);

        Assert.Equal(saved.GetProperty("id").GetInt32(), returned.GetProperty("id").GetInt32());
    }
}
