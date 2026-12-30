using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Tests.Shared;

/// <summary>
/// One stored entry of the Record, for the hosts that have no route to read it. <c>Actor</c> and <c>Action</c> are the
/// stored numbers.
/// </summary>
public sealed record StoredEntry(
    DateTime OccurredAt,
    int Actor,
    int? ActorId,
    int Action,
    int? OrderId,
    int? DeliveryId,
    int? RestaurantId,
    int? PersonId)
{
    /// <summary>The order's entries, oldest first.</summary>
    public static async Task<IReadOnlyList<StoredEntry>> ReadOfOrderAsync(IServiceProvider services, int orderId)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Database
            .SqlQuery<StoredEntry>($"""
                SELECT [OccurredAt], [Actor], [ActorId], [Action], [OrderId], [DeliveryId], [RestaurantId], [PersonId]
                FROM [RecordEntries]
                WHERE [OrderId] = {orderId}
                ORDER BY [Id]
                """)
            .ToListAsync();
    }
}
