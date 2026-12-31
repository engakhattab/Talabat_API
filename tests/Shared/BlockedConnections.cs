using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Infrastructure.Persistence;
using Xunit;

namespace Talabat.Tests.Shared;

/// <summary>Lets a race test wait until its requests have really met on the database.</summary>
public static class BlockedConnections
{
    /// <summary>
    /// Returns once SQL Server reports this many connections to the database waiting for a lock, or once
    /// <paramref name="orCompleted"/> has finished without ever waiting.
    /// </summary>
    public static async Task WaitUntilBlockedAsync(
        this IServiceProvider services, int connections, Task? orCompleted = null)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(20))
        {
            var blocked = await db.Database
                .SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value]
                    FROM sys.dm_tran_locks
                    WHERE [resource_database_id] = DB_ID() AND [request_status] = 'WAIT'
                    """)
                .SingleAsync();
            if (blocked >= connections || orCompleted is { IsCompleted: true })
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.Fail($"There were never {connections} connections waiting, so the requests did not meet.");
    }
}
