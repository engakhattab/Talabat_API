using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>
/// Who could take an order now. Tonight's count and the list of agents both ask here, so the two can't disagree.
/// </summary>
internal static class FreeAgents
{
    public static async Task<IReadOnlyList<int>> IdsAsync(
        TalabatDbContext dbContext, IClock clock, CancellationToken cancellationToken)
    {
        // An agent has one open period, so this reads a row for each Available agent. The domain says who is Free.
        var openPeriods = await dbContext.AvailabilityPeriods
            .AsNoTracking()
            .Where(period => period.EndedAt == null
                && period.State == DeliveryAgentStatus.Available
                && dbContext.Users.Any(agent => agent.Id == period.AgentId))
            .ToListAsync(cancellationToken);
        var now = clock.UtcNow;

        return openPeriods.Where(period => period.IsFreeAt(now)).Select(period => period.AgentId).ToList();
    }
}
