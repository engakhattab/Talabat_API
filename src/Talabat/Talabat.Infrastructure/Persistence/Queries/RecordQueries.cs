using Microsoft.EntityFrameworkCore;
using Talabat.Application.Common.Paging;
using Talabat.Application.RecordEntries;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>EF Core read side of the Record: an <c>AsNoTracking</c> projection, paged in SQL.</summary>
public sealed class RecordQueries : IRecordQueries
{
    private readonly TalabatDbContext _dbContext;

    public RecordQueries(TalabatDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<PagedResult<RecordEntryDto>> BrowseAsync(
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        var entries = _dbContext.RecordEntries.AsNoTracking();

        var totalCount = await entries.CountAsync(cancellationToken);
        var items = await entries
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(entry => new RecordEntryDto(
                entry.Id,
                entry.OccurredAt,
                entry.Actor,
                entry.ActorId,
                entry.Action,
                entry.OrderId,
                entry.DeliveryId,
                entry.RestaurantId,
                entry.PersonId,
                entry.ReasonCode,
                entry.Note))
            .ToListAsync(cancellationToken);

        return new PagedResult<RecordEntryDto>(items, page.Page, page.PageSize, totalCount);
    }
}
