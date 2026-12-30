using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Identity.Tests.Infrastructure;
using Xunit;

namespace Talabat.Identity.Tests;

/// <summary>
/// P8-T2, spec 014 "The first Admin" (Q15): applications are answered through the Admin API only, so the
/// development-only approve and reject routes of the identity host are gone, also in Development.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class RemovedApprovalRouteTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public RemovedApprovalRouteTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task The_identity_host_answers_no_delivery_agent_applications(string action)
    {
        var factory = new IdentityWebApplicationFactory(_fixture);
        await factory.InitializeAsync();

        try
        {
            using var client = factory.CreateClient();
            var registered = await client.PostAsync(
                "/account/register/delivery-agent",
                JsonContent.Create(new
                {
                    Email = $"agent_{Guid.NewGuid():N}@example.com",
                    Password = "P@ssw0rd123!",
                    FullName = "Pending Applicant",
                    VehicleType = 2
                }));
            var body = await registered.Content.ReadFromJsonAsync<JsonElement>();

            var response = await client.PostAsync(
                $"/account/delivery-agents/{body.GetProperty("id").GetInt32()}/{action}", null);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }
}
