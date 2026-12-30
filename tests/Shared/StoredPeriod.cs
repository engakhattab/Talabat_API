using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Tests.Shared;

/// <summary>One stored availability period, compared by value.</summary>
public sealed record StoredPeriod(
    DeliveryAgentStatus State,
    DateTime StartedAt,
    DateTime? LastSeenAt,
    DateTime? EndedAt)
{
    /// <summary>The agent's periods, oldest first.</summary>
    public static async Task<IReadOnlyList<StoredPeriod>> ReadAllAsync(IServiceProvider services, int agentId)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().AvailabilityPeriods
            .Where(period => period.AgentId == agentId)
            .OrderBy(period => period.Id)
            .Select(period => new StoredPeriod(period.State, period.StartedAt, period.LastSeenAt, period.EndedAt))
            .ToListAsync();
    }
}
