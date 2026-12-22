using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Duende.IdentityModel;

namespace Talabat.Identity;

public static class IdentityServerConfig
{
    public static IEnumerable<IdentityResource> IdentityResources =>
    new IdentityResource[]
    {
        new IdentityResources.OpenId(),
        new IdentityResources.Profile(),
        new IdentityResource("roles", "User capability roles", new[] { JwtClaimTypes.Role })
    };

    public static IEnumerable<ApiScope> ApiScopes =>
    new ApiScope[]
    {
        new ApiScope("customer.api", "Customer API Access"),
        new ApiScope("delivery.api", "Delivery Agent API Access"),
        new ApiScope("admin.api", "Admin API Access"),
        new ApiScope("owner.api", "Restaurant Owner API Access")
    };

    public static IEnumerable<ApiResource> ApiResources =>
    new ApiResource[]
    {
        new ApiResource("talabat.customer.api", "Talabat Customer Business API")
        {
            Scopes = { "customer.api" },
            UserClaims = { "role", "customer_id" }
        },
        new ApiResource("talabat.delivery.api", "Talabat Delivery Agent Business API")
        {
            Scopes = { "delivery.api" },
            UserClaims = { "role", "delivery_agent_id" }
        },
        new ApiResource("talabat.admin.api", "Talabat Admin Business API")
        {
            Scopes = { "admin.api" },
            UserClaims = { "role" }
        },
        // No restaurant claim: ownership is resolved server-side on every request (spec 013, blueprint D6).
        new ApiResource("talabat.owner.api", "Talabat Restaurant Owner Business API")
        {
            Scopes = { "owner.api" },
            UserClaims = { "role" }
        }
    };

    public static IEnumerable<Client> Clients =>
    new Client[]
    {
        new Client
        {
            ClientId = "talabat-customer-spa",
            ClientName = "Talabat Customer Single Page Application",
            AllowedGrantTypes = GrantTypes.Code,
            RequirePkce = true,
            RequireClientSecret = false,
            RedirectUris =
            {
                "http://localhost:4200/signin-callback",
                "https://oauth.pstmn.io/v1/callback",                    // dev only — remove before production
                "https://oauth.pstmn.io/v1/browser-callback",            // dev only — remove before production
                "https://localhost:7056/swagger/oauth2-redirect.html",   // dev only — remove before production
                "http://localhost:5213/swagger/oauth2-redirect.html"    // dev only — remove before production
            },
            PostLogoutRedirectUris = { "http://localhost:4200/signout-callback" },
            AllowedCorsOrigins = { "http://localhost:4200", "https://localhost:7056", "http://localhost:5213" },
            AllowedScopes =
            {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Profile,
                "roles",
                "customer.api",
                IdentityServerConstants.StandardScopes.OfflineAccess
            },
            AllowOfflineAccess = true,
            AccessTokenLifetime = 900,
            UpdateAccessTokenClaimsOnRefresh = true,
            RefreshTokenExpiration = TokenExpiration.Sliding,
            SlidingRefreshTokenLifetime = 1296000
        },
        new Client
        {
            ClientId = "talabat-delivery-spa",
            ClientName = "Talabat Delivery Agent Single Page Application",
            AllowedGrantTypes = GrantTypes.Code,
            RequirePkce = true,
            RequireClientSecret = false,
            RedirectUris =
            {
                "http://localhost:4300/signin-callback",
                "https://oauth.pstmn.io/v1/callback",                    // dev only — remove before production
                "https://oauth.pstmn.io/v1/browser-callback",            // dev only — remove before production
                "https://localhost:7225/swagger/oauth2-redirect.html",   // dev only — remove before production
                "http://localhost:5092/swagger/oauth2-redirect.html"    // dev only — remove before production
            },
            PostLogoutRedirectUris = { "http://localhost:4300/signout-callback" },
            AllowedCorsOrigins = { "http://localhost:4300", "https://localhost:7225", "http://localhost:5092" },
            AllowedScopes =
            {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Profile,
                "roles",
                "delivery.api",
                IdentityServerConstants.StandardScopes.OfflineAccess
            },
            // The Delivery Agent app's access guard reads the agent role from the ID token (issue #65).
            AlwaysIncludeUserClaimsInIdToken = true,
            AllowOfflineAccess = true,
            AccessTokenLifetime = 900,
            UpdateAccessTokenClaimsOnRefresh = true,
            RefreshTokenExpiration = TokenExpiration.Sliding,
            SlidingRefreshTokenLifetime = 1296000
        },
        new Client
        {
            ClientId = "talabat-admin-spa",
            ClientName = "Talabat Admin Single Page Application",
            AllowedGrantTypes = GrantTypes.Code,
            RequirePkce = true,
            RequireClientSecret = false,
            RedirectUris = { "http://localhost:4400/signin-callback" },
            PostLogoutRedirectUris = { "http://localhost:4400/signout-callback" },
            AllowedCorsOrigins = { "http://localhost:4400" },
            AllowedScopes =
            {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Profile,
                "roles",
                "admin.api",
                IdentityServerConstants.StandardScopes.OfflineAccess
            },
            AllowOfflineAccess = true,
            AccessTokenLifetime = 900,
            UpdateAccessTokenClaimsOnRefresh = true,
            RefreshTokenExpiration = TokenExpiration.Sliding,
            SlidingRefreshTokenLifetime = 1296000
        },
        new Client
        {
            ClientId = "talabat-owner-spa",
            ClientName = "Talabat Restaurant Owner Single Page Application",
            AllowedGrantTypes = GrantTypes.Code,
            RequirePkce = true,
            RequireClientSecret = false,
            RedirectUris = { "http://localhost:4500/signin-callback" },
            PostLogoutRedirectUris = { "http://localhost:4500/signout-callback" },
            AllowedCorsOrigins = { "http://localhost:4500" },
            AllowedScopes =
            {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Profile,
                "roles",
                "owner.api",
                IdentityServerConstants.StandardScopes.OfflineAccess
            },
            // The owner app tells an owner from a non-owner right after sign-in, from the ID token (story 3, issue #65).
            AlwaysIncludeUserClaimsInIdToken = true,
            AllowOfflineAccess = true,
            AccessTokenLifetime = 900,
            UpdateAccessTokenClaimsOnRefresh = true,
            RefreshTokenExpiration = TokenExpiration.Sliding,
            SlidingRefreshTokenLifetime = 1296000
        }
    };
}
