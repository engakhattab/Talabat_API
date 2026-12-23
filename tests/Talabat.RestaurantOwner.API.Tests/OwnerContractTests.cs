using System.Text.Json;
using Talabat.RestaurantOwner.API.Tests.Infrastructure;
using Talabat.Tests.Shared;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// User story 57: the Owner API's contract is committed and the runtime document must match it as a whole (a missing
/// file fails). Phase 7 generates the owner app's client from this file.
/// </summary>
public sealed class OwnerContractTests : IClassFixture<OwnerWebApplicationFactory>
{
    private readonly OwnerWebApplicationFactory _factory;

    public OwnerContractTests(OwnerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Runtime_document_matches_the_committed_owner_contract()
    {
        using var client = _factory.CreateClient();

        var runtimeJson = await client.GetStringAsync("/openapi/v1.json");

        OpenApiContract.AssertMatchesCommitted(runtimeJson, "Talabat.RestaurantOwner.API", "owner-api.json");
    }

    [Fact]
    public async Task Owner_routes_require_the_owner_api_scope_in_the_document()
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        var paths = document.RootElement.GetProperty("paths");
        foreach (var path in new[]
                 {
                     "/api/owner/restaurants",
                     "/api/owner/restaurants/{restaurantId}",
                     "/api/owner/restaurants/{restaurantId}/orders/active",
                     "/api/owner/restaurants/{restaurantId}/orders/history",
                     "/api/owner/orders/{orderId}"
                 })
        {
            var operation = paths.GetProperty(path).GetProperty("get");
            var requirement = Assert.Single(operation.GetProperty("security").EnumerateArray());
            Assert.Equal(["owner.api"], requirement.GetProperty("oauth2").EnumerateArray().Select(s => s.GetString()));
        }
    }

    // Phase 7 generates a typed client from this document: an id described only by a pattern would come out as a
    // string (prior art: the Customer and Delivery document-quality tests).
    [Fact]
    public async Task Numeric_schemas_declare_their_openapi_type()
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        AssertNumericSchemasDeclareTypes(document.RootElement, "$");
    }

    private static void AssertNumericSchemasDeclareTypes(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("format", out var format) &&
                format.GetString() is "int32" or "int64" or "float" or "double" or "decimal")
            {
                var expectedType = format.GetString() is "int32" or "int64" ? "integer" : "number";
                Assert.True(element.TryGetProperty("type", out var type), $"Numeric schema at {path} lacks a type.");
                Assert.Equal(expectedType, type.GetString());
            }

            foreach (var property in element.EnumerateObject())
            {
                AssertNumericSchemasDeclareTypes(property.Value, $"{path}.{property.Name}");
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertNumericSchemasDeclareTypes(item, $"{path}[]");
            }
        }
    }
}
