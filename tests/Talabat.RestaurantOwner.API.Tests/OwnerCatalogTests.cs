using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;
using Talabat.RestaurantOwner.API.Tests.Infrastructure;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// Spec 013 "Profile" and "Products", user stories 42–51, 55 and 56, issue #76: the owner edits the description and the
/// products of a restaurant they own. A foreign, missing or Removed target is a 404 and nothing is written; two
/// simultaneous saves on one restaurant end with one 409.
/// </summary>
public sealed class OwnerCatalogTests : IClassFixture<OwnerWebApplicationFactory>
{
    private const string NewDescription = "Edited by the owner.";

    private readonly OwnerWebApplicationFactory _factory;

    public OwnerCatalogTests(OwnerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    /// <summary>Every catalog write: the restaurant's description and each product command.</summary>
    public static TheoryData<string> Writes =>
        new("description", "add", "edit", "mark-available", "mark-unavailable", "remove");

    /// <summary>The writes that address one existing product.</summary>
    public static TheoryData<string> ProductWrites => new("edit", "mark-available", "mark-unavailable", "remove");

    // ---- Description -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_updates_the_description_and_only_the_description()
    {
        var (ownerId, restaurantId, _) = await ArrangeAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        var before = await ReadJsonAsync(await client.GetAsync($"/api/owner/restaurants/{restaurantId}"), HttpStatusCode.OK);

        using var response = await client.PutAsJsonAsync(
            $"/api/owner/restaurants/{restaurantId}/description",
            new { description = "  Grill and garden.  ", name = "Hijacked", pickupAddress = new { street = "Elsewhere" } });

        var body = await ReadJsonAsync(response, HttpStatusCode.OK);
        Assert.Equal("Grill and garden.", body.GetProperty("description").GetString());
        var after = await ReadJsonAsync(await client.GetAsync($"/api/owner/restaurants/{restaurantId}"), HttpStatusCode.OK);
        Assert.Equal("Grill and garden.", after.GetProperty("description").GetString());
        Assert.Equal(before.GetProperty("name").GetString(), after.GetProperty("name").GetString());
        Assert.Equal(before.GetProperty("pickupAddress").ToString(), after.GetProperty("pickupAddress").ToString());
    }

    public static TheoryData<string> InvalidDescriptions => new(
        "{}",
        """{"description":null}""",
        """{"description":""}""",
        """{"description":"   "}""",
        $$"""{"description":"{{new string('d', 1001)}}"}""");

    [Theory]
    [MemberData(nameof(InvalidDescriptions))]
    public async Task Invalid_description_is_a_400_and_nothing_changes(string json)
    {
        var (ownerId, restaurantId, _) = await ArrangeAsync();
        var before = await ReadStateAsync(restaurantId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PutAsync($"/api/owner/restaurants/{restaurantId}/description", Json(json));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ValidationFailed");
        Assert.Equal(before, await ReadStateAsync(restaurantId));
    }

    [Fact]
    public async Task Description_of_exactly_1000_characters_is_accepted()
    {
        var (ownerId, restaurantId, _) = await ArrangeAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PutAsJsonAsync(
            $"/api/owner/restaurants/{restaurantId}/description", new { description = new string('d', 1000) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- Read the catalog --------------------------------------------------------------------------------------

    [Fact]
    public async Task Catalog_lists_available_and_unavailable_products_by_name_without_the_removed_ones()
    {
        var (ownerId, restaurantId, tagineId) = await ArrangeAsync("Tagine", 80.5m);
        var falafelId = await _factory.CreateProductAsync(restaurantId, "Falafel", 20m);
        var removedId = await _factory.CreateProductAsync(restaurantId, "Molokhia", 30m);
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        await SendOkAsync(client, "mark-unavailable", restaurantId, tagineId);
        await SendOkAsync(client, "remove", restaurantId, removedId);

        var products = await GetProductsAsync(client, restaurantId);

        Assert.Equal([falafelId, tagineId], products.Select(product => product.GetProperty("id").GetInt32()));
        var tagine = products[1];
        Assert.Equal("Tagine", tagine.GetProperty("name").GetString());
        Assert.Equal("Made by a test.", tagine.GetProperty("description").GetString());
        Assert.Equal(80.5m, tagine.GetProperty("price").GetDecimal());
        Assert.False(tagine.GetProperty("isAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, tagine.GetProperty("imageUrl").ValueKind);
        Assert.True(products[0].GetProperty("isAvailable").GetBoolean());
    }

    [Fact]
    public async Task Catalog_of_a_restaurant_without_products_is_empty()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        Assert.Empty(await GetProductsAsync(client, restaurantId));
    }

    [Fact]
    public async Task Catalog_of_a_foreign_and_of_a_missing_restaurant_is_the_same_404()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var (_, foreignId, _) = await ArrangeAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var foreign = await client.GetAsync(ProductsUrl(foreignId));
        using var missing = await client.GetAsync(ProductsUrl(int.MaxValue));

        await AssertSameNotFoundAsync(foreign, missing, "RestaurantNotFound");
    }

    // ---- Add ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_adds_a_product_and_it_is_available_in_the_catalog()
    {
        var (ownerId, restaurantId, _) = await ArrangeAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(
            ProductsUrl(restaurantId), new { name = " Koshari ", description = " Rice and lentils. ", price = 45.75m });

        var added = await ReadJsonAsync(response, HttpStatusCode.Created);
        Assert.Equal("Koshari", added.GetProperty("name").GetString());
        Assert.Equal("Rice and lentils.", added.GetProperty("description").GetString());
        Assert.Equal(45.75m, added.GetProperty("price").GetDecimal());
        Assert.True(added.GetProperty("isAvailable").GetBoolean());
        var id = added.GetProperty("id").GetInt32();
        Assert.True(id > 0);
        var listed = Assert.Single(
            await GetProductsAsync(client, restaurantId), product => product.GetProperty("id").GetInt32() == id);
        Assert.Equal(added.ToString(), listed.ToString());
    }

    [Fact]
    public async Task Adding_a_name_already_on_the_menu_is_a_409_whatever_the_case()
    {
        var (ownerId, restaurantId, _) = await ArrangeAsync("Koshari");
        var before = await ReadStateAsync(restaurantId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(ProductsUrl(restaurantId), ProductBody("kOSHARI"));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "DuplicateProduct");
        Assert.Equal(before, await ReadStateAsync(restaurantId));
    }

    [Fact]
    public async Task Same_name_in_another_restaurant_is_fine()
    {
        var (ownerId, _, _) = await ArrangeAsync("Koshari");
        var secondId = await _factory.CreateRestaurantAsync(ownerId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(ProductsUrl(secondId), ProductBody("Koshari"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Name_of_a_removed_product_can_be_reused_more_than_once()
    {
        var (ownerId, restaurantId, firstId) = await ArrangeAsync("Koshari");
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        await SendOkAsync(client, "remove", restaurantId, firstId);
        using var second = await client.PostAsJsonAsync(ProductsUrl(restaurantId), ProductBody("Koshari"));
        var secondId = (await ReadJsonAsync(second, HttpStatusCode.Created)).GetProperty("id").GetInt32();
        await SendOkAsync(client, "remove", restaurantId, secondId);

        using var third = await client.PostAsJsonAsync(ProductsUrl(restaurantId), ProductBody("koshari"));

        var thirdId = (await ReadJsonAsync(third, HttpStatusCode.Created)).GetProperty("id").GetInt32();
        var product = Assert.Single(await GetProductsAsync(client, restaurantId));
        Assert.Equal(thirdId, product.GetProperty("id").GetInt32());
        Assert.Equal(3, new[] { firstId, secondId, thirdId }.Distinct().Count());
    }

    public static TheoryData<string> InvalidProducts => new(
        "{}",
        """{"description":"Fine.","price":10}""",
        """{"name":"","description":"Fine.","price":10}""",
        """{"name":"   ","description":"Fine.","price":10}""",
        $$"""{"name":"{{new string('n', 201)}}","description":"Fine.","price":10}""",
        """{"name":"Fine","price":10}""",
        """{"name":"Fine","description":" ","price":10}""",
        $$"""{"name":"Fine","description":"{{new string('d', 1001)}}","price":10}""",
        """{"name":"Fine","description":"Fine."}""",
        """{"name":"Fine","description":"Fine.","price":0}""",
        """{"name":"Fine","description":"Fine.","price":-1}""",
        """{"name":"Fine","description":"Fine.","price":0.001}""",
        """{"name":"Fine","description":"Fine.","price":10000000000000000}""",
        """{"name":"Fine","description":"Fine.","price":"free"}""");

    [Theory]
    [MemberData(nameof(InvalidProducts))]
    public async Task Invalid_product_is_a_400_on_add_and_on_edit_and_nothing_changes(string json)
    {
        var (ownerId, restaurantId, productId) = await ArrangeAsync();
        var before = await ReadStateAsync(restaurantId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var add = await client.PostAsync(ProductsUrl(restaurantId), Json(json));
        using var edit = await client.PutAsync($"{ProductsUrl(restaurantId)}/{productId}", Json(json));

        await AssertProblemAsync(add, HttpStatusCode.BadRequest, "ValidationFailed");
        await AssertProblemAsync(edit, HttpStatusCode.BadRequest, "ValidationFailed");
        Assert.Equal(before, await ReadStateAsync(restaurantId));
    }

    // ---- Edit --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_edits_name_description_and_price_and_availability_is_kept()
    {
        var (ownerId, restaurantId, productId) = await ArrangeAsync("Koshari", 40m);
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        await SendOkAsync(client, "mark-unavailable", restaurantId, productId);

        using var response = await client.PutAsJsonAsync(
            $"{ProductsUrl(restaurantId)}/{productId}",
            new { name = "Large Koshari", description = "Bigger bowl.", price = 65m });

        var edited = await ReadJsonAsync(response, HttpStatusCode.OK);
        Assert.Equal(productId, edited.GetProperty("id").GetInt32());
        Assert.Equal("Large Koshari", edited.GetProperty("name").GetString());
        Assert.Equal("Bigger bowl.", edited.GetProperty("description").GetString());
        Assert.Equal(65m, edited.GetProperty("price").GetDecimal());
        Assert.False(edited.GetProperty("isAvailable").GetBoolean());
        Assert.Equal(edited.ToString(), Assert.Single(await GetProductsAsync(client, restaurantId)).ToString());
    }

    [Fact]
    public async Task Renaming_to_another_products_name_is_a_409_and_the_product_is_kept()
    {
        var (ownerId, restaurantId, productId) = await ArrangeAsync("Koshari");
        await _factory.CreateProductAsync(restaurantId, "Tagine", 80m);
        var before = await ReadStateAsync(restaurantId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PutAsJsonAsync(
            $"{ProductsUrl(restaurantId)}/{productId}", ProductBody("TAGINE"));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "DuplicateProduct");
        Assert.Equal(before, await ReadStateAsync(restaurantId));
    }

    [Fact]
    public async Task Renaming_may_take_a_removed_products_name_and_may_recase_its_own()
    {
        var (ownerId, restaurantId, removedId) = await ArrangeAsync("Koshari");
        var productId = await _factory.CreateProductAsync(restaurantId, "Tagine", 80m);
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        await SendOkAsync(client, "remove", restaurantId, removedId);

        using var taken = await client.PutAsJsonAsync($"{ProductsUrl(restaurantId)}/{productId}", ProductBody("Koshari"));
        using var recased = await client.PutAsJsonAsync($"{ProductsUrl(restaurantId)}/{productId}", ProductBody("KOSHARI"));

        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        Assert.Equal("KOSHARI", (await ReadJsonAsync(recased, HttpStatusCode.OK)).GetProperty("name").GetString());
    }

    // ---- Availability ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_marks_a_product_unavailable_and_available_again_and_repeats_are_fine()
    {
        var (ownerId, restaurantId, productId) = await ArrangeAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        foreach (var (action, expected) in new[]
                 {
                     ("mark-unavailable", false), ("mark-unavailable", false),
                     ("mark-available", true), ("mark-available", true)
                 })
        {
            using var response = await SendAsync(client, action, restaurantId, productId);
            var product = await ReadJsonAsync(response, HttpStatusCode.OK);
            Assert.Equal(expected, product.GetProperty("isAvailable").GetBoolean());
            Assert.Equal(expected, Assert.Single(await GetProductsAsync(client, restaurantId))
                .GetProperty("isAvailable").GetBoolean());
        }
    }

    // ---- Remove ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_removes_a_product_and_the_row_is_kept_for_past_orders()
    {
        var (ownerId, restaurantId, productId) = await ArrangeAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.DeleteAsync($"{ProductsUrl(restaurantId)}/{productId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await GetProductsAsync(client, restaurantId));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.True(await db.Products.AnyAsync(product => product.Id == productId));
    }

    [Theory]
    [MemberData(nameof(ProductWrites))]
    public async Task Action_on_a_removed_product_is_the_same_404_as_a_missing_one_and_changes_nothing(string action)
    {
        var (ownerId, restaurantId, removedId) = await ArrangeAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        await SendOkAsync(client, "remove", restaurantId, removedId);
        var before = await ReadStateAsync(restaurantId);

        using var removed = await SendAsync(client, action, restaurantId, removedId);
        using var missing = await SendAsync(client, action, restaurantId, int.MaxValue);
        using var zero = await SendAsync(client, action, restaurantId, 0);

        await AssertSameNotFoundAsync(removed, missing, "ProductNotFound");
        await AssertSameNotFoundAsync(zero, missing, "ProductNotFound");
        Assert.Equal(before, await ReadStateAsync(restaurantId));
    }

    // ---- Ownership and access ----------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task Write_on_a_foreign_and_on_a_missing_restaurant_is_the_same_404_and_writes_nothing(string action)
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var (_, foreignId, productId) = await ArrangeSoTheWriteWouldChangeAsync(action);
        var before = await ReadStateAsync(foreignId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var foreign = await SendAsync(client, action, foreignId, productId);
        using var missing = await SendAsync(client, action, int.MaxValue, productId);

        await AssertSameNotFoundAsync(foreign, missing, "RestaurantNotFound");
        Assert.Equal(before, await ReadStateAsync(foreignId));
    }

    [Theory]
    [MemberData(nameof(ProductWrites))]
    public async Task Write_on_a_foreign_product_through_an_owned_restaurant_is_the_same_404_and_writes_nothing(string action)
    {
        var (ownerId, ownId, _) = await ArrangeAsync();
        var (_, foreignId, foreignProductId) = await ArrangeSoTheWriteWouldChangeAsync(action);
        var ownBefore = await ReadStateAsync(ownId);
        var foreignBefore = await ReadStateAsync(foreignId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var foreign = await SendAsync(client, action, ownId, foreignProductId);
        using var missing = await SendAsync(client, action, ownId, int.MaxValue);

        await AssertSameNotFoundAsync(foreign, missing, "ProductNotFound");
        Assert.Equal(ownBefore, await ReadStateAsync(ownId));
        Assert.Equal(foreignBefore, await ReadStateAsync(foreignId));
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task Write_needs_a_token_and_a_live_owner_capability(string action)
    {
        var (ownerId, restaurantId, productId) = await ArrangeSoTheWriteWouldChangeAsync(action);
        await _factory.SetCapabilitiesAsync(ownerId, UserType.Customer);
        var before = await ReadStateAsync(restaurantId);
        using var anonymous = _factory.CreateClient();
        using var revoked = _factory.CreateAuthenticatedClient(ownerId);

        using var unauthorized = await SendAsync(anonymous, action, restaurantId, productId);
        using var forbidden = await SendAsync(revoked, action, restaurantId, productId);

        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(before, await ReadStateAsync(restaurantId));
    }

    // ---- Concurrency (Q10, user story 55) ----------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task Every_catalog_write_changes_the_restaurants_row_version(string action)
    {
        var (ownerId, restaurantId, productId) = await ArrangeSoTheWriteWouldChangeAsync(action);
        var before = await ReadStateAsync(restaurantId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        await SendOkAsync(client, action, restaurantId, productId);

        Assert.NotEqual(before.RowVersion, (await ReadStateAsync(restaurantId)).RowVersion);
    }

    // The two writes never touch the same product row (or any product row), so only the restaurant's version can make
    // them collide.
    [Theory]
    [InlineData("description", "edit")]
    [InlineData("description", "price")]
    [InlineData("edit", "edit")]
    [InlineData("price", "price")]
    [InlineData("mark-unavailable", "remove")]
    [InlineData("add", "add")]
    [InlineData("add", "remove")]
    public async Task Two_simultaneous_saves_on_one_restaurant_end_with_one_409(string firstAction, string secondAction)
    {
        var (ownerId, restaurantId, firstProductId) = await ArrangeAsync("First dish");
        var secondProductId = await _factory.CreateProductAsync(restaurantId, "Second dish", 40m);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        _factory.SaveRendezvous.Arm();
        HttpResponseMessage[] responses;
        try
        {
            responses = await Task.WhenAll(
                SendAsync(client, firstAction, restaurantId, firstProductId, "Written by the first"),
                SendAsync(client, secondAction, restaurantId, secondProductId, "Written by the second"));
        }
        finally
        {
            _factory.SaveRendezvous.Disarm();
        }

        var statuses = string.Join(", ", responses.Select(response => (int)response.StatusCode));
        Assert.True(responses.Count(response => response.IsSuccessStatusCode) == 1, statuses);
        var loser = Assert.Single(responses, response => !response.IsSuccessStatusCode);
        await AssertProblemAsync(loser, HttpStatusCode.Conflict, "ConcurrencyConflict");

        // The loser re-reads and tries again, and its save goes through.
        var (action, productId, name) = loser == responses[0]
            ? (firstAction, firstProductId, "Written by the first")
            : (secondAction, secondProductId, "Written by the second");
        using var retry = await SendAsync(client, action, restaurantId, productId, name);
        Assert.True(retry.IsSuccessStatusCode, $"{(int)retry.StatusCode}");
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static string ProductsUrl(int restaurantId) => $"/api/owner/restaurants/{restaurantId}/products";

    private static object ProductBody(string name, decimal price = 33m) =>
        new { name, description = NewDescription, price };

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    /// <summary>Sends <paramref name="action"/> with a valid body. "price" edits only the price of a "… dish" product.</summary>
    private static Task<HttpResponseMessage> SendAsync(
        HttpClient client, string action, int restaurantId, int productId, string name = "Written by a test")
    {
        var product = $"{ProductsUrl(restaurantId)}/{productId}";
        return action switch
        {
            "description" => client.PutAsJsonAsync(
                $"/api/owner/restaurants/{restaurantId}/description", new { description = NewDescription }),
            "add" => client.PostAsJsonAsync(ProductsUrl(restaurantId), ProductBody(name)),
            "edit" => client.PutAsJsonAsync(product, ProductBody(name)),
            "price" => client.PutAsJsonAsync(product, new
            {
                name = name.EndsWith("first", StringComparison.Ordinal) ? "First dish" : "Second dish",
                description = "Made by a test.",
                price = 99m
            }),
            "mark-available" or "mark-unavailable" => client.PostAsync($"{product}/{action}", null),
            "remove" => client.DeleteAsync(product),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };
    }

    private static async Task SendOkAsync(HttpClient client, string action, int restaurantId, int productId)
    {
        using var response = await SendAsync(client, action, restaurantId, productId);
        Assert.True(
            response.IsSuccessStatusCode,
            $"{action}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private async Task<(int OwnerId, int RestaurantId, int ProductId)> ArrangeAsync(
        string productName = "Test dish", decimal price = 40m)
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId);
        var productId = await _factory.CreateProductAsync(restaurantId, productName, price);
        return (ownerId, restaurantId, productId);
    }

    /// <summary>
    /// A restaurant and product that <paramref name="action"/> would really change (unavailable before it is marked
    /// available), so a refused write that still wrote something cannot hide behind a no-op.
    /// </summary>
    private async Task<(int OwnerId, int RestaurantId, int ProductId)> ArrangeSoTheWriteWouldChangeAsync(string action)
    {
        var arranged = await ArrangeAsync();
        if (action == "mark-available")
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            var restaurant = await db.Restaurants.Include("_products").SingleAsync(r => r.Id == arranged.RestaurantId);
            restaurant.MarkProductUnavailable(arranged.ProductId);
            await db.SaveChangesAsync();
        }

        return arranged;
    }

    private static async Task<List<JsonElement>> GetProductsAsync(HttpClient client, int restaurantId)
    {
        using var response = await client.GetAsync(ProductsUrl(restaurantId));
        return (await ReadJsonAsync(response, HttpStatusCode.OK)).EnumerateArray().ToList();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == expected,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {content}");
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    private static async Task<JsonElement> AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var problem = await ReadJsonAsync(response, status);
        Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
        return problem;
    }

    private static async Task AssertSameNotFoundAsync(
        HttpResponseMessage actual, HttpResponseMessage missing, string errorCode)
    {
        var actualBody = await AssertProblemAsync(actual, HttpStatusCode.NotFound, errorCode);
        var missingBody = await AssertProblemAsync(missing, HttpStatusCode.NotFound, errorCode);
        foreach (var member in new[] { "status", "title", "detail", "errorCode" })
        {
            Assert.Equal(missingBody.GetProperty(member).ToString(), actualBody.GetProperty(member).ToString());
        }
    }

    /// <summary>The stored catalog and row version, read straight from the database rather than through the API.</summary>
    private async Task<CatalogState> ReadStateAsync(int restaurantId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = await db.Restaurants.AsNoTracking().Include("_products").SingleAsync(r => r.Id == restaurantId);
        return new CatalogState(
            restaurant.Description,
            string.Join('\n', restaurant.Products
                .OrderBy(product => product.Id)
                .Select(p => $"{p.Id}|{p.Name}|{p.Description}|{p.CurrentPrice.Amount}|{p.IsAvailable}")),
            Convert.ToBase64String(restaurant.RowVersion));
    }

    private sealed record CatalogState(string Description, string Products, string RowVersion);
}
