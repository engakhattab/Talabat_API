using System.Net;
using System.Text;
using System.Text.Json;
using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Users;
using Talabat.Identity.Tests.Infrastructure;
using Xunit;

namespace Talabat.Identity.Tests;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class IdentityServerConfigTests : IAsyncLifetime
{
    private readonly SqlServerDatabaseFixture _fixture;

    public IdentityServerConfigTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void Customer_client_has_postman_redirect_uri()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-customer-spa");

        Assert.Contains(
            "https://oauth.pstmn.io/v1/browser-callback",
            client.RedirectUris);
    }

    [Fact]
    public void Delivery_client_has_postman_redirect_uri()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-delivery-spa");

        Assert.Contains(
            "https://oauth.pstmn.io/v1/browser-callback",
            client.RedirectUris);
    }

    [Fact]
    public void Customer_client_has_update_access_token_claims_on_refresh()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-customer-spa");

        Assert.True(client.UpdateAccessTokenClaimsOnRefresh);
    }

    [Fact]
    public void Delivery_client_has_update_access_token_claims_on_refresh()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-delivery-spa");

        Assert.True(client.UpdateAccessTokenClaimsOnRefresh);
    }

    // Issue #65: the Delivery Agent app reads the agent role from the ID token (its access guard); without this the
    // role reaches only the access token and every agent is sent to /application.
    [Fact]
    public void Delivery_client_puts_the_agent_role_in_the_id_token()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-delivery-spa");

        Assert.Contains("roles", client.AllowedScopes);
        Assert.True(client.AlwaysIncludeUserClaimsInIdToken);
    }

    [Fact]
    public void Both_clients_have_900_second_access_token_lifetime()
    {
        foreach (var client in IdentityServerConfig.Clients)
        {
            Assert.Equal(900, client.AccessTokenLifetime);
        }
    }

    [Fact]
    public void Both_clients_use_sliding_refresh_token_expiration()
    {
        foreach (var client in IdentityServerConfig.Clients)
        {
            Assert.Equal(TokenExpiration.Sliding, client.RefreshTokenExpiration);
        }
    }

    [Fact]
    public void Api_resources_have_no_duplicate_role_claims()
    {
        foreach (var resource in IdentityServerConfig.ApiResources)
        {
            var roleClaims = resource.UserClaims
                .Where(c => c == JwtClaimTypes.Role || c == "role")
                .ToList();

            Assert.Single(roleClaims);
        }
    }

    [Fact]
    public void Customer_client_has_swagger_oauth2_redirect_uri()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-customer-spa");

        Assert.Contains(
            "https://localhost:7056/swagger/oauth2-redirect.html",
            client.RedirectUris);
    }

    [Fact]
    public void Delivery_client_has_swagger_oauth2_redirect_uri()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-delivery-spa");

        Assert.Contains(
            "https://localhost:7225/swagger/oauth2-redirect.html",
            client.RedirectUris);
    }

    [Fact]
    public void Customer_client_allows_swagger_cors_origin()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-customer-spa");

        Assert.Contains("https://localhost:7056", client.AllowedCorsOrigins);
    }

    [Fact]
    public void Delivery_client_allows_swagger_cors_origin()
    {
        var client = IdentityServerConfig.Clients
            .Single(c => c.ClientId == "talabat-delivery-spa");

        Assert.Contains("https://localhost:7225", client.AllowedCorsOrigins);
    }

    [Fact]
    public void Both_clients_require_pkce_and_no_client_secret()
    {
        foreach (var client in IdentityServerConfig.Clients)
        {
            Assert.True(client.RequirePkce);
            Assert.False(client.RequireClientSecret);
        }
    }

    // Postman callbacks are a development convenience for the Customer and Delivery clients only.
    private static readonly string[] PostmanEnabledClientIds = ["talabat-customer-spa", "talabat-delivery-spa"];

    [Fact]
    public void Both_clients_still_have_postman_v1_callback_redirect_uri()
    {
        foreach (var client in IdentityServerConfig.Clients.Where(c => PostmanEnabledClientIds.Contains(c.ClientId)))
        {
            Assert.Contains("https://oauth.pstmn.io/v1/callback", client.RedirectUris);
        }
    }

    [Fact]
    public void Both_clients_still_have_postman_v1_browser_callback_redirect_uri()
    {
        foreach (var client in IdentityServerConfig.Clients.Where(c => PostmanEnabledClientIds.Contains(c.ClientId)))
        {
            Assert.Contains("https://oauth.pstmn.io/v1/browser-callback", client.RedirectUris);
        }
    }

    [Fact]
    public void Admin_client_has_no_postman_redirect_uris()
    {
        var admin = Assert.Single(IdentityServerConfig.Clients, c => c.ClientId == "talabat-admin-spa");
        Assert.DoesNotContain(admin.RedirectUris, uri => uri.StartsWith("https://oauth.pstmn.io/", StringComparison.Ordinal));
    }
}
