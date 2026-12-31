using Microsoft.EntityFrameworkCore;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Interfaces;

namespace Talabat.Infrastructure.Tests.Persistence;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class OrderPersistenceTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public OrderPersistenceTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Order_snapshot_round_trips_for_customer_history_and_details()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = InfrastructureTestServices.CreateServiceProvider(database.ConnectionString);
        var dbContext = provider.GetRequiredService<TalabatDbContext>();
        var customer = await PersistenceTestData.AddCustomerAsync(dbContext);
        var repository = provider.GetRequiredService<IOrderRepository>();

        var order = Order.CreateFromCheckout(
            customer.Id,
            restaurantId: 1,
            restaurantName: "Cairo Grill",
            [PersistenceTestData.SeedCheckoutItem101, PersistenceTestData.SeedCheckoutItem102],
            PersistenceTestData.DeliveryAddress,
            PersistenceTestData.Now);

        await repository.AddAsync(order);
        await provider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();

        var saved = await repository.GetByIdForCustomerAsync(order.Id, customer.Id);
        var history = await repository.GetByCustomerIdAsync(customer.Id);

        Assert.True(order.Id > 0);
        Assert.NotNull(saved);
        Assert.Equal(465m, saved.TotalAmount.Amount);
        Assert.Equal("Tahrir Street", saved.DeliveryAddress.Street);
        Assert.Contains(saved.Items, item =>
            item.ProductId == 101
            && item.ProductName == "Mixed Grill Plate"
            && item.UnitPrice.Amount == 185m
            && item.LineTotal.Amount == 370m);
        Assert.Contains(history, item => item.Id == order.Id);
    }

    // P8-T4b: outside a transaction the database would drop the lock at once, and nobody would notice.
    [Fact]
    public async Task An_order_can_be_locked_only_inside_a_transaction()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = InfrastructureTestServices.CreateServiceProvider(database.ConnectionString);
        var repository = provider.GetRequiredService<IOrderRepository>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.LockAsync(orderId: 1));

        var found = true;
        await provider.GetRequiredService<IUnitOfWork>()
            .ExecuteInTransactionAsync(async token => found = await repository.LockAsync(orderId: 1, token));
        Assert.False(found, "There is no order 1 in a new database.");
    }

    // Phase 3 design D7 / §4 B1 test 12: the restaurant-name snapshot is stored with the order.
    [Fact]
    public async Task Order_restaurant_name_round_trips()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = InfrastructureTestServices.CreateServiceProvider(database.ConnectionString);
        var dbContext = provider.GetRequiredService<TalabatDbContext>();
        var customer = await PersistenceTestData.AddCustomerAsync(dbContext);
        var repository = provider.GetRequiredService<IOrderRepository>();

        var order = Order.CreateFromCheckout(
            customer.Id,
            restaurantId: 1,
            restaurantName: "Cairo Grill",
            [PersistenceTestData.SeedCheckoutItem101],
            PersistenceTestData.DeliveryAddress,
            PersistenceTestData.Now);
        await repository.AddAsync(order);
        await provider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        var saved = await repository.GetByIdForCustomerAsync(order.Id, customer.Id);

        Assert.NotNull(saved);
        Assert.Equal("Cairo Grill", saved.RestaurantName);
    }

    // Phase 3 design §3 / §4 B1 test 12: AddOrderRestaurantNameSnapshot adds a required column sized like
    // Restaurants.Name (no backfill: databases with orders are dropped and recreated).
    [Fact]
    public async Task Add_order_restaurant_name_snapshot_migration_applies_on_an_empty_database()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var dbContext = database.CreateContext();

        var applied = await dbContext.Database.GetAppliedMigrationsAsync();
        Assert.Contains(applied, migration => migration.EndsWith("_AddOrderRestaurantNameSnapshot", StringComparison.Ordinal));

        var column = await dbContext.Database.SqlQueryRaw<ColumnShape>("""
            SELECT IS_NULLABLE AS IsNullable, CHARACTER_MAXIMUM_LENGTH AS MaxLength
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = 'Orders' AND COLUMN_NAME = 'RestaurantName'
            """).ToListAsync();
        var shape = Assert.Single(column);
        Assert.Equal("NO", shape.IsNullable);
        Assert.Equal(200, shape.MaxLength);
    }

    private sealed record ColumnShape(string IsNullable, int? MaxLength);
}
