using Microsoft.EntityFrameworkCore;
using Talabat.Application.Common.Paging;
using Talabat.Application.RecordEntries;
using Talabat.Domain.Aggregates.RecordEntries;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>
/// EF Core read side of the Record: <c>AsNoTracking</c> projections, a page of all of it or everything about one order.
/// </summary>
public sealed class RecordQueries : IRecordQueries
{
    private readonly TalabatDbContext _dbContext;

    public RecordQueries(TalabatDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<PagedResult<RecordEntryDto>> BrowseAsync(
        RecordFilter filter,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        var entries = Matching(filter);

        var totalCount = await entries.CountAsync(cancellationToken);
        var items = await Named(NewestFirst(entries).Skip(page.Skip).Take(page.PageSize))
            .ToListAsync(cancellationToken);

        return new PagedResult<RecordEntryDto>(items, page.Page, page.PageSize, totalCount);
    }

    public async Task<IReadOnlyList<RecordEntryDto>> GetForOrderAsync(
        int orderId,
        CancellationToken cancellationToken = default) =>
        await Named(NewestFirst(Matching(new RecordFilter(OrderId: orderId)))).ToListAsync(cancellationToken);

    private static IQueryable<RecordEntry> NewestFirst(IQueryable<RecordEntry> entries) =>
        entries
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.Id);

    private IQueryable<RecordEntryDto> Named(IQueryable<RecordEntry> entries)
    {
        // The names are read past the soft-delete filters: the Record still says who it was about.
        var users = _dbContext.Users.IgnoreQueryFilters();
        var restaurants = _dbContext.Restaurants.IgnoreQueryFilters();

        return entries.Select(entry => new RecordEntryDto(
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
                entry.Note,
                users.Where(user => user.Id == entry.ActorId).Select(user => user.FullName).FirstOrDefault(),
                users.Where(user => user.Id == entry.PersonId).Select(user => user.FullName).FirstOrDefault(),
                restaurants
                    .Where(restaurant => restaurant.Id == entry.RestaurantId)
                    .Select(restaurant => restaurant.Name)
                    .FirstOrDefault()));
    }

    private IQueryable<RecordEntry> Matching(RecordFilter filter)
    {
        var entries = _dbContext.RecordEntries.AsNoTracking();

        if (filter.PersonId is { } personId)
        {
            entries = entries.Where(entry => entry.ActorId == personId || entry.PersonId == personId);
        }

        if (filter.OrderId is { } orderId)
        {
            entries = entries.Where(entry => entry.OrderId == orderId);
        }

        if (filter.RestaurantId is { } restaurantId)
        {
            entries = entries.Where(entry => entry.RestaurantId == restaurantId);
        }

        if (filter.Action is { } action)
        {
            entries = entries.Where(entry => entry.Action == action);
        }

        if (filter.From is { } from)
        {
            entries = entries.Where(entry => entry.OccurredAt >= from);
        }

        if (filter.To is { } to)
        {
            entries = entries.Where(entry => entry.OccurredAt < to);
        }

        return entries;
    }
}
