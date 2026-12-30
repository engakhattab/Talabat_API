using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T2, spec 014 "API contract": every error of the Admin API is a ProblemDetails with an <c>errorCode</c>, also
/// when ASP.NET Core refuses the request before a controller runs. And the contract says what the server insists on.
/// </summary>
public sealed class AdminErrorContractTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public AdminErrorContractTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Theory]
    [InlineData("action=Nonsense")]
    [InlineData("action=99")]
    [InlineData("from=yesterday")]
    [InlineData("orderId=abc")]
    public async Task An_unreadable_record_filter_is_refused_with_an_error_code(string filter)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);

        using var response = await admin.GetAsync($"/api/record?{filter}");

        await AssertValidationFailedAsync(response);
    }

    [Fact]
    public async Task An_unreadable_suspend_body_is_refused_with_an_error_code()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);

        using var response = await admin.PostAsync(
            $"/api/delivery-agent-applications/{_factory.ApprovedDeliveryAgentUserId}/suspend",
            new StringContent("""{"note":""", Encoding.UTF8, "application/json"));

        await AssertValidationFailedAsync(response);
    }

    /// <summary>Suspending without a note is always refused, so no client may read the contract as "optional".</summary>
    [Fact]
    public async Task The_contract_requires_the_suspension_note()
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        var body = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/delivery-agent-applications/{userId}/suspend")
            .GetProperty("post")
            .GetProperty("requestBody");
        var request = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("SuspendDeliveryAgentRequest");

        Assert.True(IsTrue(body, "required"), "The suspend body is optional in the contract.");
        Assert.False(
            IsTrue(body.GetProperty("content").GetProperty("application/json").GetProperty("schema"), "nullable"),
            "The suspend body may be null in the contract.");
        Assert.Contains("note", request.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.False(IsTrue(request.GetProperty("properties").GetProperty("note"), "nullable"), "The note may be null.");
    }

    private static bool IsTrue(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static async Task AssertValidationFailedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.TryGetProperty("errorCode", out var code), $"No errorCode: {problem}");
        Assert.Equal("ValidationFailed", code.GetString());
    }
}
