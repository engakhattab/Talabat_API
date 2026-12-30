using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Tests.Shared;

/// <summary>
/// Makes the database refuse every new entry of the Record until disposed, so a test can see what happens to the action
/// (ADR-0003). It is a real constraint that no new row passes; the rows already there are left alone.
/// </summary>
public sealed class RefusingRecord : IAsyncDisposable
{
    private readonly IServiceProvider _services;

    private RefusingRecord(IServiceProvider services)
    {
        _services = services;
    }

    public static async Task<RefusingRecord> StartAsync(IServiceProvider services)
    {
        await ExecuteAsync(
            services,
            "ALTER TABLE [RecordEntries] WITH NOCHECK ADD CONSTRAINT [CK_Test_RefuseEntries] CHECK ([Id] < 0)");
        return new RefusingRecord(services);
    }

    public async ValueTask DisposeAsync() =>
        await ExecuteAsync(_services, "ALTER TABLE [RecordEntries] DROP CONSTRAINT [CK_Test_RefuseEntries]");

    private static async Task ExecuteAsync(IServiceProvider services, string sql)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Database.ExecuteSqlRawAsync(sql);
    }
}
