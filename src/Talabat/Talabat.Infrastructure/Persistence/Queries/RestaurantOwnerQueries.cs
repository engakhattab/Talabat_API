using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.Common.Paging;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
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
                restaurant.IsPaused,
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
                IsPaused: row.IsPaused,
                IsOpen: IsOpen(row.IsActive, row.IsPaused, row.OpensAt, row.ClosesAt, localTime),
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
                restaurant.IsPaused,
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
            IsPaused: row.IsPaused,
            IsOpen: IsOpen(row.IsActive, row.IsPaused, row.OpensAt, row.ClosesAt, localTime),
            new OwnedRestaurantOpeningHours(row.OpensAt, row.ClosesAt),
            new OwnedRestaurantPickupAddress(row.Street, row.City, row.BuildingNumber, row.Floor));
    }

    public async Task<IReadOnlyList<OwnedProduct>?> GetOwnedProductsAsync(
        int ownerId,
        int restaurantId,
        CancellationToken cancellationToken = default)
    {
        if (!await OwnsRestaurantAsync(ownerId, restaurantId, cancellationToken))
        {
            return null;
        }

        return await Catalog(restaurantId).ToListAsync(cancellationToken);
    }

    public async Task<OwnedProduct?> GetOwnedProductAsync(
        int ownerId,
        int restaurantId,
        int productId,
        CancellationToken cancellationToken = default)
    {
        return await OwnsRestaurantAsync(ownerId, restaurantId, cancellationToken)
            ? await Catalog(restaurantId, productId).SingleOrDefaultAsync(cancellationToken)
            : null;
    }

    // The catalog never contains Removed products: the same rule as Restaurant.Products, on projected columns.
    private IQueryable<OwnedProduct> Catalog(int restaurantId, int? productId = null) =>
        _dbContext.Products
            .AsNoTracking()
            .Where(product => product.RestaurantId == restaurantId && !product.IsRemoved)
            .Where(product => productId == null || product.Id == productId)
            .OrderBy(product => product.Name)
            .ThenBy(product => product.Id)
            .Select(product => new OwnedProduct(
                product.Id,
                product.Name,
                product.Description,
                product.CurrentPrice.Amount,
                product.IsAvailable,
                product.ImageUrl));

    public async Task<IReadOnlyList<OwnerOrder>?> GetActiveOrdersAsync(
        int ownerId,
        int restaurantId,
        CancellationToken cancellationToken = default)
    {
        if (!await OwnsRestaurantAsync(ownerId, restaurantId, cancellationToken))
        {
            return null;
        }

        var rows = await OrderRows()
            .Where(row => row.RestaurantId == restaurantId && ActiveStatuses.Contains(row.FulfillmentStatus))
            .OrderBy(row => row.PlacedAt)
            .ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);

        return await WithLinesAsync(rows, cancellationToken);
    }

    public async Task<PagedResult<OwnerOrder>?> GetOrderHistoryAsync(
        int ownerId,
        int restaurantId,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (!await OwnsRestaurantAsync(ownerId, restaurantId, cancellationToken))
        {
            return null;
        }

        var finished = OrderRows()
            .Where(row => row.RestaurantId == restaurantId && FinishedStatuses.Contains(row.FulfillmentStatus));

        var totalCount = await finished.CountAsync(cancellationToken);
        var rows = await finished
            .OrderByDescending(row => row.PlacedAt)
            .ThenByDescending(row => row.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .ToListAsync(cancellationToken);

        var orders = await WithLinesAsync(rows, cancellationToken);
        return new PagedResult<OwnerOrder>(orders, page.Page, page.PageSize, totalCount);
    }

    public async Task<OwnerOrder?> GetOwnedOrderAsync(
        int ownerId,
        int orderId,
        CancellationToken cancellationToken = default)
    {
        var row = await OrderRows()
            .Where(row => row.Id == orderId &&
                _dbContext.Restaurants.Any(restaurant =>
                    restaurant.Id == row.RestaurantId && restaurant.OwnerId == ownerId && !restaurant.IsDeleted))
            .SingleOrDefaultAsync(cancellationToken);

        return row is null ? null : (await WithLinesAsync([row], cancellationToken)).Single();
    }

    public async Task<int?> GetOwnedOrderRestaurantIdAsync(
        int ownerId,
        int orderId,
        CancellationToken cancellationToken = default)
    {
        // The fulfillment carries the order's restaurant. The soft-delete query filters on fulfillments and restaurants
        // apply, so a deleted order or restaurant is not found.
        return await _dbContext.OrderFulfillments
            .AsNoTracking()
            .Where(fulfillment => fulfillment.OrderId == orderId &&
                _dbContext.Restaurants.Any(restaurant =>
                    restaurant.Id == fulfillment.RestaurantId && restaurant.OwnerId == ownerId))
            .Select(fulfillment => (int?)fulfillment.RestaurantId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static readonly OrderFulfillmentStatus[] ActiveStatuses =
    [
        OrderFulfillmentStatus.AwaitingRestaurant,
        OrderFulfillmentStatus.Accepted,
        OrderFulfillmentStatus.Preparing,
        OrderFulfillmentStatus.ReadyForPickup
    ];

    private static readonly OrderFulfillmentStatus[] FinishedStatuses =
    [
        OrderFulfillmentStatus.HandedOver,
        OrderFulfillmentStatus.Rejected,
        OrderFulfillmentStatus.Cancelled
    ];

    private Task<bool> OwnsRestaurantAsync(int ownerId, int restaurantId, CancellationToken cancellationToken) =>
        _dbContext.Restaurants
            .AsNoTracking()
            .AnyAsync(restaurant => restaurant.Id == restaurantId && restaurant.OwnerId == ownerId, cancellationToken);

    // One row per order: the order, its fulfillment (one per order), its customer, and — left joined — its delivery
    // (none before acceptance) and that delivery's agent (none before a claim). First names are cut in SQL (Q20), so
    // a full name never leaves the database; nothing else about a person is selected.
    // People are read without the soft-delete filter: a deleted account does not undo an order the restaurant still has
    // to cook or has finished. EF's IgnoreQueryFilters is query-wide, so the filter is restated by hand for the
    // order, its fulfillment and its delivery (and the restaurant, where a caller adds the ownership check).
    private IQueryable<OwnerOrderRow> OrderRows() =>
        from fulfillment in _dbContext.OrderFulfillments.IgnoreQueryFilters().AsNoTracking()
        where !fulfillment.IsDeleted
        join order in _dbContext.Orders.Where(order => !order.IsDeleted) on fulfillment.OrderId equals order.Id
        join customer in _dbContext.Users on order.CustomerId equals customer.Id
        join delivery in _dbContext.Deliveries.Where(delivery => !delivery.IsDeleted)
            on order.Id equals delivery.OrderId into deliveries
        from delivery in deliveries.DefaultIfEmpty()
        join agent in _dbContext.Users on delivery!.AssignedAgentId equals (int?)agent.Id into agents
        from agent in agents.DefaultIfEmpty()
        select new OwnerOrderRow
        {
            Id = order.Id,
            RestaurantId = order.RestaurantId,
            PlacedAt = fulfillment.PlacedAt,
            AcceptanceDeadline = fulfillment.AcceptanceDeadline,
            Total = order.TotalAmount.Amount,
            FulfillmentStatus = fulfillment.Status,
            CustomerFirstName = customer.FullName.IndexOf(" ") > 0
                ? customer.FullName.Substring(0, customer.FullName.IndexOf(" "))
                : customer.FullName,
            DeliveryStatus = delivery == null ? null : delivery.Status,
            DeliveryAgentFirstName = agent == null
                ? null
                : agent.FullName.IndexOf(" ") > 0
                    ? agent.FullName.Substring(0, agent.FullName.IndexOf(" "))
                    : agent.FullName,
            CancelledBy = fulfillment.CancelledBy,
            ReasonCode = fulfillment.ReasonCode,
            ReasonNote = fulfillment.ReasonNote
        };

    // The lines of every order on the page in one query (the order's items are an owned collection mapped on the
    // aggregate's private field), joined to their order in memory.
    private async Task<IReadOnlyList<OwnerOrder>> WithLinesAsync(
        IReadOnlyList<OwnerOrderRow> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var orderIds = rows.Select(row => row.Id).ToList();
        var lines = await _dbContext.Orders
            .AsNoTracking()
            .Where(order => orderIds.Contains(order.Id))
            .SelectMany(order => EF.Property<List<OrderItem>>(order, "_items")
                .Select(item => new
                {
                    OrderId = order.Id,
                    item.ProductId,
                    item.ProductName,
                    item.Quantity,
                    UnitPrice = item.UnitPrice.Amount,
                    LineTotal = item.LineTotal.Amount
                }))
            .ToListAsync(cancellationToken);

        var linesByOrder = lines
            .GroupBy(line => line.OrderId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<OwnerOrderLine>)group
                    .OrderBy(line => line.ProductId)
                    .Select(line => new OwnerOrderLine(
                        line.ProductId, line.ProductName, line.Quantity, line.UnitPrice, line.LineTotal))
                    .ToList()
                    .AsReadOnly());

        return rows
            .Select(row => new OwnerOrder(
                row.Id,
                row.RestaurantId,
                // datetime2 drops DateTimeKind; every stored time is UTC.
                DateTime.SpecifyKind(row.PlacedAt, DateTimeKind.Utc),
                DateTime.SpecifyKind(row.AcceptanceDeadline, DateTimeKind.Utc),
                linesByOrder.GetValueOrDefault(row.Id, []),
                row.Total,
                row.FulfillmentStatus,
                row.CustomerFirstName,
                row.DeliveryStatus,
                row.DeliveryAgentFirstName,
                row.CancelledBy,
                row.ReasonCode,
                row.ReasonNote))
            .ToList()
            .AsReadOnly();
    }

    private sealed class OwnerOrderRow
    {
        public int Id { get; init; }
        public int RestaurantId { get; init; }
        public DateTime PlacedAt { get; init; }
        public DateTime AcceptanceDeadline { get; init; }
        public decimal Total { get; init; }
        public OrderFulfillmentStatus FulfillmentStatus { get; init; }
        public string CustomerFirstName { get; init; } = string.Empty;
        public DeliveryStatus? DeliveryStatus { get; init; }
        public string? DeliveryAgentFirstName { get; init; }
        public CancellationActor? CancelledBy { get; init; }
        public FulfillmentReasonCode? ReasonCode { get; init; }
        public string? ReasonNote { get; init; }
    }

    // Open = listed, within the opening hours and not paused (spec 013 "Open, closed, paused"). Paused arrives with T6;
    // the hours rule is the domain's own TimeRange, so a range across midnight behaves exactly as at checkout.
    // Open = Listed and not Paused and within the Opening Hours: the same rule as Restaurant.IsOpenAt, on projected columns.
    private static bool IsOpen(bool isListed, bool isPaused, TimeOnly opensAt, TimeOnly closesAt, TimeOnly localTime) =>
        isListed && !isPaused && new TimeRange(opensAt, closesAt).Contains(localTime);
}
