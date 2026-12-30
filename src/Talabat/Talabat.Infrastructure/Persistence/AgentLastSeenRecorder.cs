using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;

namespace Talabat.Infrastructure.Persistence;

public sealed class AgentLastSeenRecorder : IAgentLastSeenRecorder
{
    private readonly TalabatDbContext _dbContext;
    private readonly IClock _clock;

    public AgentLastSeenRecorder(TalabatDbContext dbContext, IClock clock)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task RecordAsync(int agentId, CancellationToken cancellationToken = default)
    {
        var openPeriod = await _dbContext.AvailabilityPeriods
            .AsNoTracking()
            .SingleOrDefaultAsync(period => period.AgentId == agentId && period.EndedAt == null, cancellationToken);
        if (openPeriod is null)
        {
            return;
        }

        var utcNow = _clock.UtcNow;
        if (openPeriod.WasLeftBefore(utcNow))
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            await _dbContext.Database.ExecuteSqlAsync(
                AvailabilityLog.StartAgain(openPeriod, utcNow),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        else if (openPeriod.IsDueForSighting(utcNow))
        {
            // By key, and outside the open-period index, so this waits for nothing while it holds the row. Only if the
            // time is still the one that was read: a poll that arrived together with this one may have moved it.
            await _dbContext.AvailabilityPeriods
                .Where(period => period.Id == openPeriod.Id
                    && period.EndedAt == null
                    && period.LastSeenAt == openPeriod.LastSeenAt)
                .ExecuteUpdateAsync(
                    period => period.SetProperty(item => item.LastSeenAt, utcNow),
                    cancellationToken);
        }
    }
}
