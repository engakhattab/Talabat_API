using System.Net;
using System.Net.Http.Json;

namespace Talabat.Admin.API.Tests.Infrastructure;

public static class AdminAccess
{
    /// <summary>
    /// The route answers 401 without a token, and 403 for a wrong scope, a wrong role, and a token that still says Admin
    /// for an account that is not one.
    /// </summary>
    public static Task AssertOnlyAdminsCanGetAsync(this AdminWebApplicationFactory factory, string url) =>
        factory.AssertOnlyAdminsCanSendAsync(client => client.GetAsync(url));

    /// <summary>The same for a route that is posted to.</summary>
    public static Task AssertOnlyAdminsCanPostAsync(
        this AdminWebApplicationFactory factory, string url, object body) =>
        factory.AssertOnlyAdminsCanSendAsync(client => client.PostAsJsonAsync(url, body));

    private static async Task AssertOnlyAdminsCanSendAsync(
        this AdminWebApplicationFactory factory, Func<HttpClient, Task<HttpResponseMessage>> send)
    {
        using var anonymous = factory.CreateClient();
        using var wrongScope = factory.CreateClientFor(factory.AdminUserId, "Admin", "delivery.api");
        using var wrongRole = factory.CreateClientFor(factory.AdminUserId, "Customer");
        using var revoked = factory.CreateClientFor(factory.NonAdminUserId, "Admin");

        Assert.Equal(HttpStatusCode.Unauthorized, (await send(anonymous)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await send(wrongScope)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await send(wrongRole)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await send(revoked)).StatusCode);
    }
}
