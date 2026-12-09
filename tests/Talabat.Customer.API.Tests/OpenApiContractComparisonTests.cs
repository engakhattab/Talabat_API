using System.Text.Json;
using Talabat.Tests.Shared;
using Xunit;
using Xunit.Sdk;

namespace Talabat.Customer.API.Tests;

/// <summary>
/// The comparison rule behind every committed-contract parity test (design 012, "Contract parity").
/// The helper is shared by the Customer, Delivery and Admin API test projects; its own rules are tested once, here.
/// </summary>
public sealed class OpenApiContractComparisonTests
{
    [Fact]
    public void Documents_that_differ_only_in_whitespace_and_property_order_are_equal()
    {
        const string committed = """
            {
              "openapi": "3.0.4",
              "paths": { "/a": { "get": { "operationId": "A", "tags": ["x", "y"] } } },
              "components": { "schemas": { "Dto": { "type": "object", "required": ["id"] } } }
            }
            """;
        const string runtime =
            """{"components":{"schemas":{"Dto":{"required":["id"],"type":"object"}}},"paths":{"/a":{"get":{"tags":["x","y"],"operationId":"A"}}},"openapi":"3.0.4"}""";

        Assert.Empty(Differences(committed, runtime));
    }

    [Fact]
    public void A_changed_value_is_reported_with_its_path()
    {
        var differences = Differences(
            """{ "paths": { "/a": { "get": { "operationId": "A" } } } }""",
            """{ "paths": { "/a": { "get": { "operationId": "B" } } } }""");

        var difference = Assert.Single(differences);
        Assert.Contains("$.paths['/a'].get.operationId", difference);
    }

    [Fact]
    public void A_property_missing_from_the_runtime_document_is_reported()
    {
        var differences = Differences(
            """{ "components": { "schemas": { "OrderSummaryDto": { "properties": { "id": {}, "restaurantName": {} } } } } }""",
            """{ "components": { "schemas": { "OrderSummaryDto": { "properties": { "id": {} } } } } }""");

        var difference = Assert.Single(differences);
        Assert.Contains("$.components.schemas.OrderSummaryDto.properties.restaurantName", difference);
        Assert.Contains("missing from the runtime document", difference);
    }

    [Fact]
    public void A_property_missing_from_the_committed_contract_is_reported()
    {
        var differences = Differences(
            """{ "components": { "schemas": { "Dto": { "properties": { "id": {} } } } } }""",
            """{ "components": { "schemas": { "Dto": { "properties": { "id": {}, "extra": {} } } } } }""");

        var difference = Assert.Single(differences);
        Assert.Contains("$.components.schemas.Dto.properties.extra", difference);
        Assert.Contains("missing from the committed contract", difference);
    }

    [Fact]
    public void Array_order_is_significant()
    {
        var differences = Differences(
            """{ "enum": ["Pending", "Assigned"] }""",
            """{ "enum": ["Assigned", "Pending"] }""");

        Assert.NotEmpty(differences);
        Assert.Contains(differences, d => d.Contains("$.enum[0]"));
    }

    [Fact]
    public void A_different_array_length_is_reported()
    {
        var differences = Differences(
            """{ "required": ["id", "name"] }""",
            """{ "required": ["id"] }""");

        Assert.Contains(differences, d => d.Contains("$.required"));
    }

    [Fact]
    public void A_different_json_kind_is_reported()
    {
        var differences = Differences("""{ "maxLength": 50 }""", """{ "maxLength": "50" }""");

        var difference = Assert.Single(differences);
        Assert.Contains("$.maxLength", difference);
    }

    [Fact]
    public void A_missing_committed_file_fails_naming_the_file_and_how_to_regenerate_it()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "sample-api.json");

        var failure = Assert.Throws<FailException>(
            () => OpenApiContract.AssertMatchesFile("""{ "openapi": "3.0.4" }""", missingPath, "Talabat.Sample.API"));

        Assert.Contains("sample-api.json", failure.Message);
        Assert.Contains("missing", failure.Message);
        Assert.Contains("regenerate", failure.Message);
        Assert.Contains("dotnet build src/Talabat/Talabat.Sample.API", failure.Message);
        Assert.Contains("-p:OpenApiGenerateDocumentsOnBuild=true", failure.Message);
        Assert.Contains("npm run api:copy", failure.Message);
    }

    [Fact]
    public void A_drifted_committed_file_fails_listing_the_difference()
    {
        var path = WriteTempContract("""{ "openapi": "3.0.4", "info": { "title": "Old" } }""");

        var failure = Assert.Throws<FailException>(
            () => OpenApiContract.AssertMatchesFile("""{ "openapi": "3.0.4", "info": { "title": "New" } }""", path, "Talabat.Sample.API"));

        Assert.Contains("$.info.title", failure.Message);
        Assert.Contains("regenerate", failure.Message);
    }

    [Fact]
    public void The_request_dependent_top_level_servers_list_is_ignored()
    {
        var path = WriteTempContract("""{ "openapi": "3.0.4", "paths": {} }""");

        OpenApiContract.AssertMatchesFile(
            """{ "openapi": "3.0.4", "servers": [ { "url": "http://localhost/" } ], "paths": {} }""",
            path,
            "Talabat.Sample.API");
    }

    [Fact]
    public void A_servers_member_below_the_root_still_counts()
    {
        var path = WriteTempContract("""{ "paths": { "/a": { "get": {} } } }""");

        var failure = Assert.Throws<FailException>(() => OpenApiContract.AssertMatchesFile(
            """{ "paths": { "/a": { "get": { "servers": [ { "url": "https://other/" } ] } } } }""",
            path,
            "Talabat.Sample.API"));

        Assert.Contains("$.paths['/a'].get.servers", failure.Message);
    }

    [Fact]
    public void A_matching_committed_file_passes()
    {
        var path = WriteTempContract("""{ "info": { "version": "1.0.0", "title": "T" }, "openapi": "3.0.4" }""");

        OpenApiContract.AssertMatchesFile("""{"openapi":"3.0.4","info":{"title":"T","version":"1.0.0"}}""", path, "Talabat.Sample.API");
    }

    private static IReadOnlyList<string> Differences(string committed, string runtime)
    {
        using var committedDocument = JsonDocument.Parse(committed);
        using var runtimeDocument = JsonDocument.Parse(runtime);
        return OpenApiContract.FindDifferences(committedDocument.RootElement, runtimeDocument.RootElement);
    }

    private static string WriteTempContract(string json)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sample-api.json");
        File.WriteAllText(path, json);
        return path;
    }
}
