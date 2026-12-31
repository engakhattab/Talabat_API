using System.Net;

namespace Talabat.Admin.API.Tests.Infrastructure;

public static class AdminAccess
{
    /// <summary>
    /// The route answers 401 without a token, and 403 for a wrong scope, a wrong role, and a token that still says Admin
    /// for an account that is not one.
    /// </summary>
    public static async Task AssertOnlyAdminsCanGetAsync(this AdminWebApplicationFactory factory, string url)
    {
        using var anonymous = factory.CreateClient();
        using var wrongScope = factory.CreateClientFor(factory.AdminUserId, "Admin", "delivery.api");
        using var wrongRole = factory.CreateClientFor(factory.AdminUserId, "Customer");
        using var revoked = factory.CreateClientFor(factory.NonAdminUserId, "Admin");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongScope.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongRole.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await revoked.GetAsync(url)).StatusCode);
    }
}
