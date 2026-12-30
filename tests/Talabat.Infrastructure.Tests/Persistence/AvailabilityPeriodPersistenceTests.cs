using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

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
}
