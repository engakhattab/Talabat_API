using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Tests.Persistence;

/// <summary>
/// <c>AddAvailabilityPeriods</c> (P8-T1, ADR-0004) on a database that already has agents: the log starts at the
/// migration, with one open period per approved agent in their current state.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class AvailabilityPeriodsMigrationTests
{
    private const string LastMigrationBeforePeriods = "20261222132538_AddProductRemoval";

    /// <summary>The database server's clock starts the periods and may differ a little from the test's.</summary>
    private static readonly TimeSpan ClockDifference = TimeSpan.FromMinutes(1);

    private readonly SqlServerDatabaseFixture _fixture;

    public AvailabilityPeriodsMigrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migration_opens_one_period_per_approved_agent_in_their_current_state()
    {
        await using var database = await _fixture.CreateDatabaseAsync(LastMigrationBeforePeriods);
        await using var dbContext = database.CreateContext();
        var offline = await AddAgentAsync(dbContext, "offline", DeliveryAgentStatus.Offline);
        var available = await AddAgentAsync(dbContext, "available", DeliveryAgentStatus.Available);
        var busy = await AddAgentAsync(dbContext, "busy", DeliveryAgentStatus.Busy);
        var suspended = await AddAgentAsync(dbContext, "suspended", DeliveryAgentStatus.Suspended);
        await AddApplicantAsync(dbContext, "pending");
        await PersistenceTestData.AddCustomerAsync(dbContext);

        var before = DateTime.UtcNow;
        await dbContext.GetService<IMigrator>().MigrateAsync();
        var after = DateTime.UtcNow;

        var periods = await dbContext.AvailabilityPeriods.AsNoTracking().OrderBy(period => period.AgentId).ToListAsync();
        Assert.Equal(
            [
                (offline, DeliveryAgentStatus.Offline),
                (available, DeliveryAgentStatus.Available),
                (busy, DeliveryAgentStatus.Busy),
                (suspended, DeliveryAgentStatus.Suspended)
            ],
            periods.Select(period => (period.AgentId, period.State)));
        Assert.All(periods, period =>
        {
            Assert.InRange(period.StartedAt, before - ClockDifference, after + ClockDifference);
            Assert.Null(period.LastSeenAt);
            Assert.Null(period.EndedAt);
        });
    }

    [Fact]
    public async Task An_agent_from_before_the_migration_ends_their_first_period_with_their_next_change()
    {
        await using var database = await _fixture.CreateDatabaseAsync(LastMigrationBeforePeriods);
        await using var dbContext = database.CreateContext();
        var agentId = await AddAgentAsync(dbContext, "available", DeliveryAgentStatus.Available);
        await dbContext.GetService<IMigrator>().MigrateAsync();
        dbContext.ChangeTracker.Clear();

        var agent = await dbContext.Users.SingleAsync(user => user.Id == agentId);
        agent.GoOffline();
        await dbContext.SaveChangesAsync();

        var periods = await dbContext.AvailabilityPeriods.AsNoTracking().OrderBy(period => period.Id).ToListAsync();
        Assert.Equal(
            [DeliveryAgentStatus.Available, DeliveryAgentStatus.Offline],
            periods.Select(period => period.State));
        Assert.NotNull(periods[0].EndedAt);
        Assert.Null(periods[1].EndedAt);
    }

    /// <summary>
    /// Writes the agent's columns with SQL: saving an approved agent through the context would also write their period,
    /// into a table this database doesn't have yet.
    /// </summary>
    private static async Task<int> AddAgentAsync(TalabatDbContext dbContext, string name, DeliveryAgentStatus state)
    {
        var id = await AddApplicantAsync(dbContext, name);
        await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE [AspNetUsers]
            SET [AgentApprovalStatus] = {(int)AgentApprovalStatus.Approved},
                [DeliveryAgentStatus] = {(int)state},
                [UserType] = {(int)UserType.DeliveryAgent}
            WHERE [Id] = {id};
            """);
        return id;
    }

    private static async Task<int> AddApplicantAsync(TalabatDbContext dbContext, string name)
    {
        var applicant = User.Register($"{name}@test.com", $"{name}@test.com", name);
        applicant.SubmitDeliveryAgentApplication(VehicleType.Bike);
        dbContext.Users.Add(applicant);
        await dbContext.SaveChangesAsync();
        return applicant.Id;
    }
}
