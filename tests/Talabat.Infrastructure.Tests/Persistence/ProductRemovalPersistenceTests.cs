using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Talabat.Domain.ValueObjects;

namespace Talabat.Infrastructure.Tests.Persistence;

/// <summary>
/// <c>AddProductRemoval</c> (spec 013 "Persistence", Q14; issue #76): a removed flag that defaults to false, and a
/// unique product name per restaurant that ignores removed products. No backfill.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class ProductRemovalPersistenceTests
{
    private const string LastMigrationBeforeRemoval = "20261222125801_AddRestaurantPause";

    private readonly SqlServerDatabaseFixture _fixture;

    public ProductRemovalPersistenceTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migration_applies_on_an_existing_database_and_leaves_every_product_in_the_catalog()
    {
        await using var database = await _fixture.CreateDatabaseAsync(LastMigrationBeforeRemoval);
        await using var dbContext = database.CreateContext();

        await dbContext.GetService<IMigrator>().MigrateAsync();

        Assert.Contains(await dbContext.Database.GetAppliedMigrationsAsync(), id => id.EndsWith("_AddProductRemoval"));
        Assert.False(dbContext.Database.HasPendingModelChanges());
        var restaurant = await dbContext.Restaurants.Include("_products").SingleAsync(item => item.Id == 1);
        Assert.Equal([101, 102], restaurant.Products.Select(product => product.Id).Order());
    }

    [Fact]
    public async Task Removed_product_stays_removed_after_a_reload_and_its_name_can_be_stored_again()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using (var dbContext = database.CreateContext())
        {
            var restaurant = await dbContext.Restaurants.Include("_products").SingleAsync(item => item.Id == 1);
            restaurant.RemoveProduct(101);
            await dbContext.SaveChangesAsync();
            restaurant.AddProduct("Mixed Grill Plate", "The new plate.", new Money(200m), null);
            await dbContext.SaveChangesAsync();
        }

        await using var reload = database.CreateContext();
        var reloaded = await reload.Restaurants.Include("_products").SingleAsync(item => item.Id == 1);
        Assert.Null(reloaded.FindProduct(101));
        Assert.Single(reloaded.Products, product => product.Name == "Mixed Grill Plate");
        Assert.Equal(2, await reload.Products.CountAsync(product => product.Name == "Mixed Grill Plate"));
    }
}
