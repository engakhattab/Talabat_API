using Talabat.Domain.DomainServices.StuckOrders;
using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.AdminOrders;
using Talabat.Application.Common.Paging;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>EF Core read side of the Admin's orders: <c>AsNoTracking</c> projections, paged in SQL.</summary>
public sealed class AdminOrderQueries : IAdminOrderQueries
{
    private readonly TalabatDbContext _dbContext;
    private readonly StuckOrderRule _stuckOrderRule;
    private readonly IClock _clock;

    public AdminOrderQueries(TalabatDbContext dbContext, StuckOrderRule stuckOrderRule, IClock clock)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _stuckOrderRule = stuckOrderRule ?? throw new ArgumentNullException(nameof(stuckOrderRule));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<PagedResult<AdminOrderSummary>> BrowseAsync(
        AdminOrderFilter filter,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        var orders = Matching(filter);

        var totalCount = await orders.CountAsync(cancellationToken);
        var rows = await Columns(orders
                .OrderByDescending(row => row.Fulfillment.PlacedAt)
                .ThenByDescending(row => row.Order.Id)
                .Skip(page.Skip)
                .Take(page.PageSize)
                .Select(row => new ListedOrder
                {
                    Row = row,
                    Problem = (StuckOrderProblem?)null,
                    ProblemBeganAt = (DateTime?)null
                }))
            .ToListAsync(cancellationToken);

        var items = rows.Select(Summary).ToList().AsReadOnly();

        return new PagedResult<AdminOrderSummary>(items, page.Page, page.PageSize, totalCount);
    }

    public async Task<PagedResult<StuckOrderSummary>> BrowseStuckAsync(
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        var stuck = _stuckOrderRule.Among(Facts(), _clock.UtcNow);

        var totalCount = await stuck.CountAsync(cancellationToken);
        // One statement, so a row's status and its problem are of the same moment.
        var oldestFirst =
            (from found in stuck
             join row in OrderRow.All(_dbContext) on found.OrderId equals row.Order.Id
             select new ListedOrder { Row = row, Problem = found.Problem, ProblemBeganAt = found.BeganAt })
            .OrderBy(order => order.ProblemBeganAt)
            .ThenBy(order => order.Row.Order.Id)
            .Skip(page.Skip)
            .Take(page.PageSize);
        var rows = await Columns(oldestFirst).ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new StuckOrderSummary(Summary(row), row.Problem!.Value, row.ProblemBeganAt!.Value))
            .ToList()
            .AsReadOnly();

        return new PagedResult<StuckOrderSummary>(items, page.Page, page.PageSize, totalCount);
    }

    public async Task<AdminOrderDetails?> GetAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var row = await OrderRow.All(_dbContext)
            .Where(row => row.Order.Id == orderId)
            .Select(row => new
            {
                row.Order.Id,
                row.Order.TotalAmount.Amount,
                row.Order.CustomerId,
                CustomerName = row.Customer.FullName,
                CustomerPhone = row.Customer.PhoneNumber,
                CustomerEmail = row.Customer.Email,
                row.Order.RestaurantId,
                row.Order.RestaurantName,
                // The restaurant and its owner are read past the soft-delete filter too (see OrderRow.All).
                KitchenPhone = _dbContext.Users
                    .Where(owner => _dbContext.Restaurants.Any(restaurant =>
                        restaurant.Id == row.Order.RestaurantId && restaurant.OwnerId == owner.Id))
                    .Select(owner => owner.PhoneNumber)
                    .FirstOrDefault(),
                row.Order.DeliveryAddress.Street,
                row.Order.DeliveryAddress.City,
                row.Order.DeliveryAddress.BuildingNumber,
                row.Order.DeliveryAddress.Floor,
                Fulfillment = new AdminOrderFulfillment(
                    row.Fulfillment.Status,
                    row.Fulfillment.PlacedAt,
                    row.Fulfillment.AcceptanceDeadline,
                    row.Fulfillment.AcceptedAt,
                    row.Fulfillment.PreparingAt,
                    row.Fulfillment.ReadyAt,
                    row.Fulfillment.HandedOverAt,
                    row.Fulfillment.RejectedAt,
                    row.Fulfillment.CancelledAt),
                Delivery = row.Delivery == null
                    ? null
                    : new AdminOrderDelivery(
                        row.Delivery.Id,
                        row.Delivery.Status,
                        row.Delivery.AssignedAt,
                        row.Delivery.ArrivedAtRestaurantAt,
                        row.Delivery.PickedUpAt,
                        row.Delivery.OutForDeliveryAt,
                        row.Delivery.DeliveredAt,
                        row.Delivery.CancelledAt,
                        row.Delivery.FailedAt),
                AgentId = row.Agent == null ? (int?)null : row.Agent.Id,
                AgentName = row.Agent == null ? null : row.Agent.FullName,
                AgentPhone = row.Agent == null ? null : row.Agent.PhoneNumber,
                AgentEmail = row.Agent == null ? null : row.Agent.Email,
                row.Fulfillment.CancelledBy,
                row.Fulfillment.ReasonCode,
                row.Fulfillment.ReasonNote,
                FailureReasonCode = row.Delivery == null ? null : row.Delivery.FailureReasonCode,
                FailureNote = row.Delivery == null ? null : row.Delivery.FailureReason
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var lines = await _dbContext.Orders
            .AsNoTracking()
            .Where(order => order.Id == orderId)
            .SelectMany(order => EF.Property<List<OrderItem>>(order, "_items"))
            .OrderBy(item => item.ProductId)
            .Select(item => new AdminOrderLine(
                item.ProductId, item.ProductName, item.Quantity, item.UnitPrice.Amount, item.LineTotal.Amount))
            .ToListAsync(cancellationToken);

        // A fulfillment ends rejected or cancelled before the hand-over and a delivery fails only after it, so an
        // order never has both reasons.
        var failed = row.Delivery?.Status == DeliveryStatus.Failed;

        return new AdminOrderDetails(
            row.Id,
            row.Fulfillment.PlacedAt,
            CustomerOrderStatusMapper.StatusOf(row.Fulfillment.Status, row.Delivery?.Status),
            row.Amount,
            lines.AsReadOnly(),
            new AdminOrderPerson(row.CustomerId, row.CustomerName, row.CustomerPhone, row.CustomerEmail),
            new AdminOrderRestaurant(row.RestaurantId, row.RestaurantName, row.KitchenPhone),
            row.AgentId is { } agentId
                ? new AdminOrderPerson(agentId, row.AgentName!, row.AgentPhone, row.AgentEmail)
                : null,
            new AdminOrderAddress(row.Street, row.City, row.BuildingNumber, row.Floor),
            row.Fulfillment,
            row.Delivery,
            row.CancelledBy,
            failed ? row.FailureReasonCode : row.ReasonCode,
            failed ? row.FailureNote : row.ReasonNote);
    }

    // What the Stuck Order rule needs of every order. A Release leaves no time on the delivery, so the last one comes
    // from the Record; grouped and joined, so that the database works it out once however often the rule reads it.
    private IQueryable<StuckOrderFacts> Facts()
    {
        var lastReleases = _dbContext.RecordEntries
            .AsNoTracking()
            .Where(entry => entry.Action == RecordAction.DeliveryReleased)
            .GroupBy(entry => entry.OrderId)
            .Select(releases => new { OrderId = releases.Key, At = releases.Max(entry => entry.OccurredAt) });

        return
            from row in OrderRow.All(_dbContext)
            join release in lastReleases on (int?)row.Order.Id equals release.OrderId into found
            from release in found.DefaultIfEmpty()
            select new StuckOrderFacts
            {
                OrderId = row.Order.Id,
                Fulfillment = row.Fulfillment.Status,
                Delivery = row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status,
                AcceptanceDeadline = row.Fulfillment.AcceptanceDeadline,
                AcceptedAt = row.Fulfillment.AcceptedAt,
                ReadyAt = row.Fulfillment.ReadyAt,
                LastReleasedAt = release == null ? (DateTime?)null : release.At,
                AssignedAt = row.Delivery == null ? null : row.Delivery.AssignedAt,
                ArrivedAtRestaurantAt = row.Delivery == null ? null : row.Delivery.ArrivedAtRestaurantAt,
                PickedUpAt = row.Delivery == null ? null : row.Delivery.PickedUpAt,
                FailedAt = row.Delivery == null ? null : row.Delivery.FailedAt
            };
    }

    // The columns of a row in either list of orders.
    private static IQueryable<OrderColumns> Columns(IQueryable<ListedOrder> orders) =>
        orders.Select(order => new OrderColumns
        {
            Id = order.Row.Order.Id,
            PlacedAt = order.Row.Fulfillment.PlacedAt,
            FulfillmentStatus = order.Row.Fulfillment.Status,
            DeliveryStatus = order.Row.Delivery == null ? (DeliveryStatus?)null : order.Row.Delivery.Status,
            Total = order.Row.Order.TotalAmount.Amount,
            RestaurantId = order.Row.Order.RestaurantId,
            RestaurantName = order.Row.Order.RestaurantName,
            CustomerId = order.Row.Order.CustomerId,
            CustomerName = order.Row.Customer.FullName,
            AgentId = order.Row.Delivery == null ? null : order.Row.Delivery.AssignedAgentId,
            AgentName = order.Row.Agent == null ? null : order.Row.Agent.FullName,
            Problem = order.Problem,
            ProblemBeganAt = order.ProblemBeganAt
        });

    private static AdminOrderSummary Summary(OrderColumns row) =>
        new(
            row.Id,
            row.PlacedAt,
            CustomerOrderStatusMapper.StatusOf(row.FulfillmentStatus, row.DeliveryStatus),
            row.Total,
            row.RestaurantId,
            row.RestaurantName,
            row.CustomerId,
            row.CustomerName,
            row.AgentId,
            row.AgentName);

    private IQueryable<OrderRow> Matching(AdminOrderFilter filter)
    {
        var orders = OrderRow.All(_dbContext);

        if (filter.Status is { } status)
        {
            var stages = CustomerOrderStatusMapper.StagesOf(status);
            var deliveries = stages.Deliveries;
            orders = orders.Where(row => row.Fulfillment.Status == stages.Fulfillment
                && deliveries.Contains(row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status));
        }

        if (filter.RestaurantId is { } restaurantId)
        {
            orders = orders.Where(row => row.Order.RestaurantId == restaurantId);
        }

        if (filter.AgentId is { } agentId)
        {
            orders = orders.Where(row => row.Delivery != null && row.Delivery.AssignedAgentId == agentId);
        }

        if (filter.From is { } from)
        {
            orders = orders.Where(row => row.Fulfillment.PlacedAt >= from);
        }

        if (filter.To is { } to)
        {
            orders = orders.Where(row => row.Fulfillment.PlacedAt < to);
        }

        if (filter.Stuck is { } stuck)
        {
            var stuckIds = _stuckOrderRule.Among(Facts(), _clock.UtcNow).Select(order => order.OrderId);
            orders = stuck
                ? orders.Where(row => stuckIds.Contains(row.Order.Id))
                : orders.Where(row => !stuckIds.Contains(row.Order.Id));
        }

        return orders;
    }

    /// <summary>An order to list, with its problem when the list is that of the Stuck Orders.</summary>
    private sealed class ListedOrder
    {
        public required OrderRow Row { get; init; }
        public StuckOrderProblem? Problem { get; init; }
        public DateTime? ProblemBeganAt { get; init; }
    }

    private sealed class OrderColumns
    {
        public int Id { get; init; }
        public DateTime PlacedAt { get; init; }
        public OrderFulfillmentStatus FulfillmentStatus { get; init; }
        public DeliveryStatus? DeliveryStatus { get; init; }
        public decimal Total { get; init; }
        public int RestaurantId { get; init; }
        public required string RestaurantName { get; init; }
        public int CustomerId { get; init; }
        public required string CustomerName { get; init; }
        public int? AgentId { get; init; }
        public string? AgentName { get; init; }
        public StuckOrderProblem? Problem { get; init; }
        public DateTime? ProblemBeganAt { get; init; }
    }
}
