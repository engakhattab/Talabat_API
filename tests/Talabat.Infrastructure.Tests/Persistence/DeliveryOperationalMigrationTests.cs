using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Talabat.Infrastructure.Tests.Persistence;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class DeliveryOperationalMigrationTests
{
    private const string PreviousMigration = "20260807105019_AddCartExpiredStatus";

    // Phase 3 design D7: AddOrderRestaurantNameSnapshot has no backfill, so a database that holds orders cannot
    // migrate past it. This backfill test therefore stops at the last migration before it.
    private const string LastMigrationBeforeRestaurantNameSnapshot = "20261202174903_AddDeliveryFailureReasonCode";
    private readonly SqlServerDatabaseFixture _fixture;

    public DeliveryOperationalMigrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migration_BackfillsExistingDeliveryFromRepositoryOwnedRestaurant()
    {
        await using var database = await _fixture.CreateDatabaseAsync(PreviousMigration);
        await using var dbContext = database.CreateContext();
        var customer = await PersistenceTestData.AddCustomerAsync(dbContext);
        // Inserted with SQL in the old schema: the current Order model has columns this schema does not have yet.
        var orderId = (await dbContext.Database.SqlQuery<int>($"""
            INSERT INTO [Orders]
                ([CustomerId], [RestaurantId], [DeliveryStreet], [DeliveryCity], [DeliveryBuildingNumber],
                 [DeliveryFloor], [TotalAmount], [CreatedAt], [IsDeleted])
            OUTPUT INSERTED.[Id] AS [Value]
            VALUES
                ({customer.Id}, 1, N'Tahrir Street', N'Cairo', N'10', N'2', 185.00,
                 {PersistenceTestData.Now}, CAST(0 AS bit));
            """).ToListAsync()).Single();

        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Deliveries]
                ([OrderId], [CustomerId], [RestaurantId], [Status],
                 [DeliveryStreet], [DeliveryCity], [DeliveryBuildingNumber], [DeliveryFloor],
                 [CreatedAt], [IsDeleted])
            VALUES
                ({orderId}, {customer.Id}, 1, 1,
                 N'Old Dropoff Street', N'Giza', N'20', N'3',
                 {PersistenceTestData.Now}, CAST(0 AS bit));
            """);

        await dbContext.GetService<IMigrator>().MigrateAsync(LastMigrationBeforeRestaurantNameSnapshot);

        // Read with SQL, as it was written: the current Delivery model has columns this schema does not have yet.
        var delivery = await dbContext.Database.SqlQuery<BackfilledDelivery>($"""
            SELECT [RestaurantName], [RestaurantPickupStreet] AS [PickupStreet], [RestaurantPickupCity] AS [PickupCity],
                   [RestaurantPickupBuildingNumber] AS [PickupBuildingNumber], [RestaurantPickupFloor] AS [PickupFloor],
                   [DeliveryStreet]
            FROM [Deliveries]
            WHERE [OrderId] = {orderId}
            """).SingleAsync();

        Assert.Equal(
            new BackfilledDelivery(
                "Cairo Grill", "1 Demo Grill Street", "Cairo", "1", "Ground Floor", "Old Dropoff Street"),
            delivery);
    }

    private sealed record BackfilledDelivery(
        string RestaurantName,
        string PickupStreet,
        string PickupCity,
        string PickupBuildingNumber,
        string PickupFloor,
        string DeliveryStreet);

    [Fact]
    public async Task Migration_BlocksUnknownRestaurantWithoutTruthfulPickupAddress()
    {
        await using var database = await _fixture.CreateDatabaseAsync(PreviousMigration);
        await using var dbContext = database.CreateContext();

        await dbContext.Database.ExecuteSqlRawAsync("""
            INSERT INTO [Restaurants]
                ([Name], [Description], [OpeningStart], [OpeningEnd], [IsActive], [CreatedAt], [IsDeleted])
            VALUES
                (N'Existing Restaurant', N'Existing non-demo data', '08:00', '22:00',
                 CAST(1 AS bit), SYSUTCDATETIME(), CAST(0 AS bit));
            """);

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => dbContext.GetService<IMigrator>().MigrateAsync());

        Assert.Contains("truthful pickup address", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
