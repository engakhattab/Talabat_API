using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// A token is a snapshot: these callers all carry a valid Admin role and the admin.api scope, and only the stored
/// account decides whether they still get in.
/// </summary>
public sealed class PersistedAdminAccessTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public PersistedAdminAccessTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = _factory.CreateClient();
    }

    [Fact]
    public async Task Admin_with_the_stored_capability_is_allowed()
    {
        var userId = await CreateUserAsync(UserType.Admin);

        Assert.Equal(HttpStatusCode.OK, await ListApplicationsAsync(userId.ToString()));
    }

    [Fact]
    public async Task Admin_who_also_holds_another_capability_is_allowed()
    {
        var userId = await CreateUserAsync(UserType.Admin | UserType.Customer);

        Assert.Equal(HttpStatusCode.OK, await ListApplicationsAsync(userId.ToString()));
    }

    [Fact]
    public async Task Admin_role_in_the_token_without_the_stored_capability_is_forbidden()
    {
        var userId = await CreateUserAsync(UserType.Customer);

        Assert.Equal(HttpStatusCode.Forbidden, await ListApplicationsAsync(userId.ToString()));
    }

    [Fact]
    public async Task Deactivated_admin_is_forbidden()
    {
        var userId = await CreateUserAsync(UserType.Admin, user => user.Deactivate());

        Assert.Equal(HttpStatusCode.Forbidden, await ListApplicationsAsync(userId.ToString()));
    }

    [Fact]
    public async Task Soft_deleted_admin_is_forbidden()
    {
        var userId = await CreateUserAsync(UserType.Admin, user => user.SoftDelete(DateTime.UtcNow, "test"));

        Assert.Equal(HttpStatusCode.Forbidden, await ListApplicationsAsync(userId.ToString()));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("not-a-number")]
    [InlineData("2147483647")]
    public async Task Subject_that_is_not_a_stored_user_is_forbidden(string subject)
    {
        Assert.Equal(HttpStatusCode.Forbidden, await ListApplicationsAsync(subject));
    }

    private async Task<HttpStatusCode> ListApplicationsAsync(string subject)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject);
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "Admin");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "admin.api");

        using var response = await client.GetAsync("/api/delivery-agent-applications");
        return response.StatusCode;
    }

    private async Task<int> CreateUserAsync(UserType userType, Action<User>? arrange = null)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();

        var email = $"{Guid.NewGuid():N}@test.com";
        var user = User.Register(email, email, "Access Test User");
        Assert.True((await users.CreateAsync(user, "Password1!")).Succeeded);

        db.Entry(user).Property(nameof(User.UserType)).CurrentValue = userType;
        arrange?.Invoke(user);
        await db.SaveChangesAsync();
        return user.Id;
    }
}
