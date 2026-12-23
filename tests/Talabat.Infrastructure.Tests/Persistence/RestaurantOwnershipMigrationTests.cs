using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Talabat.Infrastructure.Tests.Persistence;

/// <summary>
/// <c>AddRestaurantOwnership</c> (spec 013, Persistence; issue #71): an additive owner column with a foreign key to
/// the users table, an index, and the restaurant row version. No backfill: seeded restaurants stay unowned.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class RestaurantOwnershipMigrationTests
{
    private const string LastMigrationBeforeOwnership = "20261203123558_AddOrderRestaurantNameSnapshot";

    private readonly SqlServerDatabaseFixture _fixture;

    public RestaurantOwnershipMigrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migration_applies_on_a_database_with_the_existing_migrations_and_leaves_restaurants_unowned()
    {
        await using var database = await _fixture.CreateDatabaseAsync(LastMigrationBeforeOwnership);
        await using var dbContext = database.CreateContext();
        var customer = await PersistenceTestData.AddCustomerAsync(dbContext);
        await PersistenceTestData.AddOrderAsync(dbContext, customer.Id);

        await dbContext.GetService<IMigrator>().MigrateAsync();
        dbContext.ChangeTracker.Clear();

        Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
        var restaurants = await dbContext.Restaurants.OrderBy(restaurant => restaurant.Id).ToListAsync();
        Assert.Equal(["Cairo Grill", "Nile Pizza"], restaurants.Select(restaurant => restaurant.Name).Take(2));
        Assert.All(restaurants, restaurant => Assert.Null(restaurant.OwnerId));
        Assert.All(restaurants, restaurant => Assert.NotEmpty(restaurant.RowVersion));
    }

    [Fact]
    public async Task Fresh_database_matches_the_model_and_persists_an_owner()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var dbContext = database.CreateContext();
        Assert.False(dbContext.Database.HasPendingModelChanges());
        var owner = await PersistenceTestData.AddCustomerAsync(dbContext);
        var cairoGrill = await dbContext.Restaurants.SingleAsync(restaurant => restaurant.Id == 1);
        var versionBefore = cairoGrill.RowVersion;

        cairoGrill.AssignOwner(owner.Id);
        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        var reloaded = await dbContext.Restaurants.SingleAsync(restaurant => restaurant.Id == 1);
        Assert.Equal(owner.Id, reloaded.OwnerId);
        Assert.NotEqual(versionBefore, reloaded.RowVersion);
    }

    [Fact]
    public async Task Owner_must_be_an_existing_user()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var dbContext = database.CreateContext();
        var cairoGrill = await dbContext.Restaurants.SingleAsync(restaurant => restaurant.Id == 1);

        cairoGrill.AssignOwner(999_999);

        await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
    }
}
