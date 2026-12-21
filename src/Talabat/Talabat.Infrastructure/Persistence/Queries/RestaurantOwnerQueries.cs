using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Time;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>
/// EF Core read side of the Restaurant Owner (spec 013, blueprint D9): <c>AsNoTracking</c> projections filtered on the
/// owner in SQL, so another owner's rows never leave the database. Nothing here is tracked or saved.
/// </summary>
public sealed class RestaurantOwnerQueries : IRestaurantOwnerQueries
{
    private readonly TalabatDbContext _dbContext;
    private readonly IClock _clock;

    public RestaurantOwnerQueries(TalabatDbContext dbContext, IClock clock)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<IReadOnlyList<OwnedRestaurantSummary>> GetOwnedRestaurantsAsync(
        int ownerId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _dbContext.Restaurants
            .AsNoTracking()
            .Where(restaurant => restaurant.OwnerId == ownerId)
            .OrderBy(restaurant => restaurant.Name)
            .ThenBy(restaurant => restaurant.Id)
            .Select(restaurant => new
            {
                restaurant.Id,
                restaurant.Name,
                restaurant.IsActive,
                OpensAt = restaurant.OpeningHours.Start,
                ClosesAt = restaurant.OpeningHours.End
            })
            .ToListAsync(cancellationToken);

        var localTime = RestaurantLocalTimeProvider.ToRestaurantLocalTime(_clock.UtcNow);

        return rows
            .Select(row => new OwnedRestaurantSummary(
                row.Id,
                row.Name,
                IsListed: row.IsActive,
                IsPaused: false,
                IsOpen: IsOpen(row.IsActive, row.OpensAt, row.ClosesAt, localTime),
                new OwnedRestaurantOpeningHours(row.OpensAt, row.ClosesAt)))
            .ToList()
            .AsReadOnly();
    }

    public async Task<OwnedRestaurantDetails?> GetOwnedRestaurantAsync(
        int ownerId,
        int restaurantId,
        CancellationToken cancellationToken = default)
    {
        var row = await _dbContext.Restaurants
            .AsNoTracking()
            .Where(restaurant => restaurant.Id == restaurantId && restaurant.OwnerId == ownerId)
            .Select(restaurant => new
            {
                restaurant.Id,
                restaurant.Name,
                restaurant.Description,
                restaurant.IsActive,
                OpensAt = restaurant.OpeningHours.Start,
                ClosesAt = restaurant.OpeningHours.End,
                restaurant.PickupAddress.Street,
                restaurant.PickupAddress.City,
                restaurant.PickupAddress.BuildingNumber,
                restaurant.PickupAddress.Floor
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var localTime = RestaurantLocalTimeProvider.ToRestaurantLocalTime(_clock.UtcNow);

        return new OwnedRestaurantDetails(
            row.Id,
            row.Name,
            row.Description,
            IsListed: row.IsActive,
            IsPaused: false,
            IsOpen: IsOpen(row.IsActive, row.OpensAt, row.ClosesAt, localTime),
            new OwnedRestaurantOpeningHours(row.OpensAt, row.ClosesAt),
            new OwnedRestaurantPickupAddress(row.Street, row.City, row.BuildingNumber, row.Floor));
    }

    // Open = listed, within the opening hours and not paused (spec 013 "Open, closed, paused"). Paused arrives with T6;
    // the hours rule is the domain's own TimeRange, so a range across midnight behaves exactly as at checkout.
    private static bool IsOpen(bool isListed, TimeOnly opensAt, TimeOnly closesAt, TimeOnly localTime) =>
        isListed && new TimeRange(opensAt, closesAt).Contains(localTime);
}
