using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Users;
using Talabat.Identity.Tests.Infrastructure;
using Xunit;

namespace Talabat.Identity.Tests;

/// <summary>
/// Spec 013 "Identity" (P6-T3, issue #72): the Owner API scope and resource, and the owner SPA client. The last test
/// runs the real authorization code + PKCE flow and proves the ID token carries the role (the Phase 5 B3 lesson).
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class OwnerClientTests
{
    private const string OwnerClientId = "talabat-owner-spa";
    private const string RedirectUri = "http://localhost:4500/signin-callback";

    private readonly SqlServerDatabaseFixture _fixture;

    public OwnerClientTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void Owner_api_scope_exists()
    {
        Assert.Single(IdentityServerConfig.ApiScopes, scope => scope.Name == "owner.api");
    }

    [Fact]
    public void Owner_api_resource_carries_only_the_owner_scope_and_the_role_claim()
    {
        var resource = Assert.Single(IdentityServerConfig.ApiResources, r => r.Name == "talabat.owner.api");

        Assert.Equal(["owner.api"], resource.Scopes);
        // No restaurant claim: ownership is resolved server-side on every request (blueprint D6).
        Assert.Equal(["role"], resource.UserClaims);
    }

    [Fact]
    public void Owner_client_is_a_public_pkce_client_on_port_4500()
    {
        var client = OwnerClient();

        Assert.Equal(GrantTypes.Code, client.AllowedGrantTypes);
        Assert.True(client.RequirePkce);
        Assert.False(client.RequireClientSecret);
        Assert.Equal([RedirectUri], client.RedirectUris);
        Assert.Equal(["http://localhost:4500/signout-callback"], client.PostLogoutRedirectUris);
        Assert.Equal(["http://localhost:4500"], client.AllowedCorsOrigins);
    }

    [Fact]
    public void Owner_client_may_request_exactly_the_owner_scopes()
    {
        var client = OwnerClient();

        Assert.Equal(
            new[]
            {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Profile,
                "roles",
                "owner.api",
                IdentityServerConstants.StandardScopes.OfflineAccess
            }.Order(),
            client.AllowedScopes.Order());
        Assert.DoesNotContain("admin.api", client.AllowedScopes);
    }

    [Fact]
    public void Owner_client_uses_the_delivery_clients_lifetimes_and_sliding_refresh()
    {
        var owner = OwnerClient();
        var delivery = Assert.Single(IdentityServerConfig.Clients, c => c.ClientId == "talabat-delivery-spa");

        Assert.True(owner.AllowOfflineAccess);
        Assert.Equal(delivery.AccessTokenLifetime, owner.AccessTokenLifetime);
        Assert.Equal(delivery.RefreshTokenExpiration, owner.RefreshTokenExpiration);
        Assert.Equal(delivery.SlidingRefreshTokenLifetime, owner.SlidingRefreshTokenLifetime);
        Assert.Equal(delivery.UpdateAccessTokenClaimsOnRefresh, owner.UpdateAccessTokenClaimsOnRefresh);
    }

    [Fact]
    public void Owner_client_always_puts_user_claims_in_the_id_token()
    {
        Assert.True(OwnerClient().AlwaysIncludeUserClaimsInIdToken);
    }

    [Fact]
    public async Task Id_token_issued_to_the_owner_client_carries_the_restaurant_owner_role()
    {
        var host = new IdentityWebApplicationFactory(_fixture);
        await host.InitializeAsync();
        try
        {
            const string password = "P@ssw0rd123!";
            var email = $"owner_{Guid.NewGuid():N}@example.com";
            await CreateRestaurantOwnerAsync(host, email, password);

            using var client = host.Factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                BaseAddress = new Uri("https://localhost")
            });
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

            // 1. Authorize: not signed in yet, so Identity sends us to its login page.
            using var authorize = await client.GetAsync(
                "/connect/authorize?client_id=" + OwnerClientId +
                "&response_type=code" +
                "&scope=" + Uri.EscapeDataString("openid profile roles owner.api") +
                "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
                "&state=state-1&nonce=nonce-1" +
                "&code_challenge=" + challenge + "&code_challenge_method=S256");
            AssertRedirect(authorize);
            var loginUrl = authorize.Headers.Location!.ToString();
            Assert.Contains("/auth/login", loginUrl);
            var returnUrl = Uri.UnescapeDataString(loginUrl[(loginUrl.IndexOf("ReturnUrl=", StringComparison.Ordinal) + "ReturnUrl=".Length)..]);

            // 2. Sign in through the real login page.
            using var loginPage = await client.GetAsync(loginUrl);
            var antiforgery = AntiforgeryToken(await loginPage.Content.ReadAsStringAsync());
            using var login = await client.PostAsync("/auth/login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Input.Email"] = email,
                ["Input.Password"] = password,
                ["ReturnUrl"] = returnUrl,
                ["__RequestVerificationToken"] = antiforgery
            }));
            AssertRedirect(login);

            // 3. Back to authorize: the code comes back on the owner app's redirect URI.
            using var callback = await client.GetAsync(login.Headers.Location!.ToString());
            AssertRedirect(callback);
            var redirect = callback.Headers.Location!.ToString();
            Assert.StartsWith(RedirectUri, redirect);
            var code = QueryValue(redirect, "code");

            // 4. Redeem the code with the PKCE verifier.
            using var token = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = OwnerClientId,
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["code_verifier"] = verifier
            }));
            var tokenJson = await token.Content.ReadAsStringAsync();
            Assert.True(token.StatusCode == HttpStatusCode.OK, tokenJson);
            using var tokenResponse = JsonDocument.Parse(tokenJson);

            using var idToken = JwtPayload(tokenResponse.RootElement.GetProperty("id_token").GetString()!);
            Assert.Equal(OwnerClientId, idToken.RootElement.GetProperty("aud").GetString());
            Assert.Contains("RestaurantOwner", RoleValues(idToken.RootElement));

            using var accessToken = JwtPayload(tokenResponse.RootElement.GetProperty("access_token").GetString()!);
            Assert.Contains("talabat.owner.api", AudienceValues(accessToken.RootElement));
            Assert.Contains("RestaurantOwner", RoleValues(accessToken.RootElement));
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    private static Client OwnerClient() =>
        Assert.Single(IdentityServerConfig.Clients, c => c.ClientId == OwnerClientId);

    private static void AssertRedirect(HttpResponseMessage response) =>
        Assert.True((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is not null,
            $"Expected a redirect, got {(int)response.StatusCode} {response.Headers.Location}");

    private static async Task CreateRestaurantOwnerAsync(IdentityWebApplicationFactory host, string email, string password)
    {
        using var scope = host.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = User.Register(email, email, "Owner Flow User");
        var created = await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        var grant = await scope.ServiceProvider.GetRequiredService<IUserCapabilityService>().GrantRestaurantOwnerAsync(user.Id);
        Assert.True(grant.IsSuccess, grant.Error?.Message);
    }

    private static string AntiforgeryToken(string html)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "The login page has no antiforgery token.");
        return match.Groups[1].Value;
    }

    private static string QueryValue(string url, string name)
    {
        var query = url[(url.IndexOf('?') + 1)..];
        var pair = query.Split('&').Single(p => p.StartsWith(name + "=", StringComparison.Ordinal));
        return Uri.UnescapeDataString(pair[(name.Length + 1)..]);
    }

    private static JsonDocument JwtPayload(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        return JsonDocument.Parse(Convert.FromBase64String(payload));
    }

    private static IEnumerable<string> RoleValues(JsonElement payload) => StringOrArray(payload, "role");

    private static IEnumerable<string> AudienceValues(JsonElement payload) => StringOrArray(payload, "aud");

    private static IEnumerable<string> StringOrArray(JsonElement payload, string claim)
    {
        if (!payload.TryGetProperty(claim, out var value)) return [];
        return value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(v => v.GetString()!).ToList()
            : [value.GetString()!];
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
