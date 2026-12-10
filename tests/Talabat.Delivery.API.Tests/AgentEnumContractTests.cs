using System.Net.Http.Headers;
using System.Text.Json;
using Talabat.Delivery.API.Tests.Infrastructure;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// Phase 5 B1 (frontend design D2): the Delivery API sends the agent enums as names, so its document must describe
/// them as string enums with those names. Otherwise a generated client is typed as numbers.
/// </summary>
public sealed class AgentEnumContractTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public AgentEnumContractTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AgentStatusSchema_IsStringEnumWithItsNames()
    {
        var schemas = await FetchSchemasAsync();

        Assert.Equal(["Offline", "Available", "Busy", "Suspended"], EnumNames(schemas, "DeliveryAgentStatus"));
    }

    [Fact]
    public async Task ApprovalAndVehicleSchemas_AreStringEnumsWithTheirNames()
    {
        var schemas = await FetchSchemasAsync();

        Assert.Equal(["PendingApproval", "Approved", "Rejected"], EnumNames(schemas, "AgentApprovalStatus"));
        Assert.Equal(["Bike", "Motorcycle", "Car"], EnumNames(schemas, "VehicleType"));
    }

    [Fact]
    public async Task GetStatus_ReturnsANameListedInTheContractEnum()
    {
        var schemas = await FetchSchemasAsync();
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, _factory.DeliveryAgentUserId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "DeliveryAgent");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "delivery.api");

        using var status = JsonDocument.Parse(await client.GetStringAsync("/api/agent/status"));

        Assert.Contains(status.RootElement.GetProperty("status").GetString(), EnumNames(schemas, "DeliveryAgentStatus"));
    }

    private async Task<JsonElement> FetchSchemasAsync()
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        return document.RootElement.GetProperty("components").GetProperty("schemas").Clone();
    }

    private static string[] EnumNames(JsonElement schemas, string schemaName)
    {
        var schema = schemas.GetProperty(schemaName);
        Assert.True(schema.TryGetProperty("enum", out var values), $"{schemaName} has no enum: {schema}");
        // A nullable use of the enum adds a trailing null entry (the generator's convention, as in FulfillmentReasonCode).
        return values.EnumerateArray()
            .Where(value => value.ValueKind != JsonValueKind.Null)
            .Select(value => value.GetString() ?? string.Empty)
            .ToArray();
    }
}
