using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Development.E2E;
using Talabat.Infrastructure.Persistence;
using Talabat.Infrastructure.Tests.Persistence;

namespace Talabat.Infrastructure.Tests.Development.E2E;

/// <summary>
/// The test Restaurant Owner that <c>prepare</c> creates or repairs (spec 013, E2E provisioner and Seam 5; issue #71):
/// marker-owned, password only from <c>E2E_OWNER_PASSWORD</c>, owner of restaurant 1 "Cairo Grill", which stays listed.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class E2ERestaurantOwnerFixtureTests
{
    private const string Marker = "TALABAT-E2E-P6-OWNER";
    private const string CustomerEmail = "e2e.owner.phase3customer@talabat.test";
    private const string AdminEmail = "e2e.owner.admin@talabat.test";
    private const string AgentEmail = "e2e.owner.agent@talabat.test";
    private const string OwnerEmail = "e2e.owner@talabat.test";
    private const string Password = "E2e-Owner-Fixture1!";
    private const int CairoGrillId = 1;

    private static readonly E2ETestAccounts Accounts =
        new(Marker, CustomerEmail, AdminEmail, AgentEmail, Password, OwnerEmail);

    private readonly SqlServerDatabaseFixture _fixture;

    public E2ERestaurantOwnerFixtureTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Prepare_creates_the_test_owner_who_owns_Cairo_Grill_and_can_sign_in()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);

        var result = await E2ETestHost.PrepareAsync(provider);

        Assert.NotNull(result.RestaurantOwner);
        Assert.Equal(OwnerEmail, result.RestaurantOwner!.Email);
        Assert.Equal(CairoGrillId, result.RestaurantOwner.RestaurantId);
        await AssertOwnerFixtureAsync(provider, result.RestaurantOwner.Id, expectPassword: true);
    }

    [Fact]
    public async Task Rerunning_prepare_is_idempotent()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);

        var first = await E2ETestHost.PrepareAsync(provider);
        var stampAfterFirst = await ReadSecurityStampAsync(provider, first.RestaurantOwner!.Id);
        var second = await E2ETestHost.PrepareAsync(provider);

        Assert.Equal(first.RestaurantOwner, second.RestaurantOwner);
        Assert.Equal(stampAfterFirst, await ReadSecurityStampAsync(provider, second.RestaurantOwner!.Id));
        await using var scope = provider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.Equal(1, await dbContext.Users.CountAsync(user => user.Email == OwnerEmail));
        await AssertOwnerFixtureAsync(provider, second.RestaurantOwner.Id, expectPassword: true);
    }

    [Fact]
    public async Task Prepare_repairs_a_damaged_owner_fixture()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        var first = await E2ETestHost.PrepareAsync(provider);
        var ownerId = first.RestaurantOwner!.Id;

        await using (var scope = provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var owner = await dbContext.Users.SingleAsync(user => user.Id == ownerId);
            dbContext.Entry(owner).Property(user => user.UserType).CurrentValue = UserType.None;
            await dbContext.SaveChangesAsync();
            Assert.True((await userManager.RemoveFromRoleAsync(owner, "RestaurantOwner")).Succeeded);

            var cairoGrill = await dbContext.Restaurants.SingleAsync(restaurant => restaurant.Id == CairoGrillId);
            dbContext.Entry(cairoGrill).Property(restaurant => restaurant.OwnerId).CurrentValue = null;
            cairoGrill.Deactivate();
            await dbContext.SaveChangesAsync();
        }

        var repaired = await E2ETestHost.PrepareAsync(provider);

        Assert.Equal(ownerId, repaired.RestaurantOwner!.Id);
        await AssertOwnerFixtureAsync(provider, ownerId, expectPassword: true);
    }

    [Fact]
    public async Task Without_E2E_OWNER_PASSWORD_the_owner_exists_but_cannot_sign_in()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(
            database.ConnectionString,
            Environments.Development,
            Accounts,
            withOwnerPassword: false);

        var result = await E2ETestHost.PrepareAsync(provider);

        Assert.NotNull(result.RestaurantOwner);
        await AssertOwnerFixtureAsync(provider, result.RestaurantOwner!.Id, expectPassword: false);
    }

    [Fact]
    public async Task Prepare_output_names_the_owner_and_restaurant_but_carries_no_credential()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);

        var result = await E2ETestHost.PrepareAsync(provider);
        var json = E2EProvisioningJson.Serialize(result);

        using var document = JsonDocument.Parse(json);
        var owner = document.RootElement.GetProperty("restaurantOwner");
        Assert.Equal(result.RestaurantOwner!.Id, owner.GetProperty("id").GetInt32());
        Assert.Equal(OwnerEmail, owner.GetProperty("email").GetString());
        Assert.Equal(CairoGrillId, owner.GetProperty("restaurantId").GetInt32());
        Assert.DoesNotContain(Password, json, StringComparison.Ordinal);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Prepare_refuses_an_existing_owner_email_that_is_not_marker_owned()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await using (var scope = provider.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            Assert.True((await userManager.CreateAsync(User.Register(OwnerEmail, OwnerEmail, "A real person"))).Succeeded);
        }

        var exception = await Assert.ThrowsAsync<E2EProvisioningException>(() => E2ETestHost.PrepareAsync(provider));

        Assert.Equal("owner_fixture_not_owned", exception.Code);
        await using var verificationScope = provider.CreateAsyncScope();
        var dbContext = verificationScope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.Null(await dbContext.Restaurants
            .Where(restaurant => restaurant.Id == CairoGrillId)
            .Select(restaurant => restaurant.OwnerId)
            .SingleAsync());
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Prepare_with_an_owner_configured_is_refused_outside_Development_and_E2E(string environment)
    {
        const string unreachableConnection =
            "Server=127.0.0.1,1;Database=NeverContacted;User Id=none;Password=none;Connect Timeout=1;TrustServerCertificate=True";
        await using var provider = E2ETestHost.CreateProvider(unreachableConnection, environment, Accounts);

        var exception = await Assert.ThrowsAsync<E2EProvisioningException>(() => E2ETestHost.PrepareAsync(provider));

        Assert.Equal("unsupported_environment", exception.Code);
    }

    private static async Task AssertOwnerFixtureAsync(ServiceProvider provider, int ownerId, bool expectPassword)
    {
        await using var scope = provider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();

        var owner = await dbContext.Users.SingleAsync(user => user.Id == ownerId);
        Assert.Equal(OwnerEmail, owner.Email);
        Assert.True(owner.IsActive);
        Assert.True(owner.UserType.HasFlag(UserType.RestaurantOwner));
        Assert.True(await userManager.IsInRoleAsync(owner, "RestaurantOwner"));
        Assert.Equal(expectPassword, await userManager.HasPasswordAsync(owner));
        if (expectPassword)
        {
            Assert.True(await userManager.CheckPasswordAsync(owner, Password));
        }

        var cairoGrill = await dbContext.Restaurants.SingleAsync(restaurant => restaurant.Id == CairoGrillId);
        Assert.Equal("Cairo Grill", cairoGrill.Name);
        Assert.Equal(ownerId, cairoGrill.OwnerId);
        Assert.True(cairoGrill.IsActive);
    }

    private static async Task<string?> ReadSecurityStampAsync(ServiceProvider provider, int userId)
    {
        await using var scope = provider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await dbContext.Users
            .Where(user => user.Id == userId)
            .Select(user => user.SecurityStamp)
            .SingleAsync();
    }
}
