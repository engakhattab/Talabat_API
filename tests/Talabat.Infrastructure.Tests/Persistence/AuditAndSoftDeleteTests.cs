using Microsoft.EntityFrameworkCore;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.Interfaces;

namespace Talabat.Infrastructure.Tests.Persistence;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class AuditAndSoftDeleteTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public AuditAndSoftDeleteTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Audit_interceptor_stamps_created_and_modified_timestamps()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = InfrastructureTestServices.CreateServiceProvider(database.ConnectionString);
        var repository = provider.GetRequiredService<IUserRepository>();
        var unitOfWork = provider.GetRequiredService<IUnitOfWork>();

        var user = User.Register("audited", "audited@test.com", "Audited Customer");
        user.InitializeCustomerProfile("Audited Customer", 28, null);

        var dbContext = provider.GetRequiredService<TalabatDbContext>();
        dbContext.Users.Add(user);
        await unitOfWork.SaveChangesAsync();

        user.UpdateCustomerProfile("Audited Customer Updated", 29, null);
        repository.Update(user);
        await unitOfWork.SaveChangesAsync();

        Assert.NotEqual(default, user.CreatedAt);
        Assert.NotNull(user.ModifiedAt);
        Assert.Null(user.CreatedBy);
        Assert.Null(user.ModifiedBy);
    }

    [Fact]
    public async Task Soft_deleted_rows_are_excluded_from_repository_reads()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = InfrastructureTestServices.CreateServiceProvider(database.ConnectionString);
        var repository = provider.GetRequiredService<IUserRepository>();
        var unitOfWork = provider.GetRequiredService<IUnitOfWork>();

        var user = User.Register("deleted", "deleted@test.com", "Deleted Customer");
        user.InitializeCustomerProfile("Deleted Customer", 40, null);

        var dbContext = provider.GetRequiredService<TalabatDbContext>();
        dbContext.Users.Add(user);
        await unitOfWork.SaveChangesAsync();

        user.SoftDelete(PersistenceTestData.Now, deletedBy: null);
        repository.Update(user);
        await unitOfWork.SaveChangesAsync();

        var found = await repository.GetByIdAsync(user.Id);

        Assert.Null(found);
    }

    // Phase 5 B1 test 6 (frontend preflight F1): a stored timestamp must come back as UTC, or the API sends it
    // without a time zone and a browser reads it as local time.
    [Fact]
    public async Task Timestamps_read_back_from_the_database_are_utc()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = InfrastructureTestServices.CreateServiceProvider(database.ConnectionString);
        var user = User.Register("utc", "utc@test.com", "Utc Customer");
        user.InitializeCustomerProfile("Utc Customer", 30, null);
        using (var writeScope = provider.CreateScope())
        {
            var writer = writeScope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            writer.Users.Add(user);
            await writer.SaveChangesAsync();
            user.SoftDelete(PersistenceTestData.Now, deletedBy: null);
            await writer.SaveChangesAsync();
        }

        using var readScope = provider.CreateScope();
        var reader = readScope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var stored = await reader.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(found => found.Id == user.Id);

        Assert.Equal(DateTimeKind.Utc, stored.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, stored.DeletedAt?.Kind);
    }
}
