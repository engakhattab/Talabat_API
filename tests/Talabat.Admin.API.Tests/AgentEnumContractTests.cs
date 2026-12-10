using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// Phase 5 B1 (frontend design D2): the Admin API sends the approval status and the vehicle type as names, so its
/// document must describe them as string enums with those names.
/// </summary>
public sealed class AgentEnumContractTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public AgentEnumContractTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ApprovalAndVehicleSchemas_AreStringEnumsWithTheirNames()
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["PendingApproval", "Approved", "Rejected"], EnumNames(schemas, "AgentApprovalStatus"));
        Assert.Equal(["Bike", "Motorcycle", "Car"], EnumNames(schemas, "VehicleType"));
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
