using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Tests.Persistence;

/// <summary>P8-T1 (ADR-0004): the database itself refuses a second open period for one agent.</summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class AvailabilityPeriodPersistenceTests
{
    private const int DuplicateKey = 2601;

    private readonly SqlServerDatabaseFixture _fixture;

    public AvailabilityPeriodPersistenceTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task An_agent_cannot_have_two_open_periods()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var dbContext = database.CreateContext();
        var agent = await PersistenceTestData.AddAvailableAgentAsync(dbContext);

        var secondOpenPeriod = () => dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO [AvailabilityPeriods] ([AgentId], [State], [StartedAt])
            VALUES ({agent.Id}, 1, {PersistenceTestData.Now});
            """);

        var exception = await Assert.ThrowsAsync<SqlException>(secondOpenPeriod);
        Assert.Equal(DuplicateKey, exception.Number);
    }

    /// <summary>
    /// On a small table SQL Server prefers to read every row, also the ones another agent's claim has locked. Two
    /// agents who claim at the same moment would then wait for each other, and one of the claims would be killed.
    /// </summary>
    [Fact]
    public async Task One_agents_change_does_not_wait_for_anothers()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var firstContext = database.CreateContext();
        await using var secondContext = database.CreateContext();
        var firstAgent = await PersistenceTestData.AddAvailableAgentAsync(firstContext);
        var secondAgent = User.Register("second@test.com", "second@test.com", "Second Agent");
        secondAgent.SubmitDeliveryAgentApplication(VehicleType.Bike);
        secondAgent.ApproveDeliveryAgentApplication();
        secondContext.Users.Add(secondAgent);
        await secondContext.SaveChangesAsync();

        await using var unfinished = await firstContext.Database.BeginTransactionAsync();
        firstAgent.GoOffline();
        await firstContext.SaveChangesAsync();

        secondContext.Database.SetCommandTimeout(TimeSpan.FromSeconds(5));
        secondAgent.GoOnline();
        await secondContext.SaveChangesAsync();

        var openStates = await secondContext.AvailabilityPeriods
            .Where(period => period.AgentId == secondAgent.Id && period.EndedAt == null)
            .Select(period => period.Id)
            .CountAsync();
        Assert.Equal(1, openStates);
    }
}
