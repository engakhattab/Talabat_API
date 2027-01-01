using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.AdminOrders;
using Talabat.Application.Common.Paging;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.DomainServices.StuckOrders;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>
/// EF Core read side of the Admin's orders: <c>AsNoTracking</c> projections, paged in SQL. The list of Stuck Orders is
/// the exception: the domain rule judges the orders that can be stuck, and they are ordered and paged in memory.
/// </summary>
/// <remarks>
/// Who is Handling a Stuck Order is not stored: it is read from the newest Admin entry of the Record.
/// </remarks>
public sealed class AdminOrderQueries : IAdminOrderQueries
{
    private readonly TalabatDbContext _dbContext;
    private readonly StuckOrderDomainService _stuckOrders;
    private readonly IClock _clock;

    public AdminOrderQueries(TalabatDbContext dbContext, StuckOrderDomainService stuckOrders, IClock clock)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _stuckOrders = stuckOrders ?? throw new ArgumentNullException(nameof(stuckOrders));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<PagedResult<AdminOrderSummary>> BrowseAsync(
        AdminOrderFilter filter,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        var orders = await MatchingAsync(filter, cancellationToken);

        var totalCount = await orders.CountAsync(cancellationToken);
        var rows = await Columns(orders
                .OrderByDescending(row => row.Fulfillment.PlacedAt)
                .ThenByDescending(row => row.Order.Id)
                .Skip(page.Skip)
                .Take(page.PageSize))
            .ToListAsync(cancellationToken);

        var items = rows.Select(Summary).ToList().AsReadOnly();

        return new PagedResult<AdminOrderSummary>(items, page.Page, page.PageSize, totalCount);
    }

    public async Task<PagedResult<StuckOrderSummary>> BrowseStuckAsync(
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        var now = _clock.UtcNow;
        var stuck = await JudgeAsync(OrderRow.All(_dbContext), now, cancellationToken);
        var onPage = stuck.Skip(page.Skip).Take(page.PageSize).ToList();

        var items = await StuckRowsAsync(onPage, now, cancellationToken);

        return new PagedResult<StuckOrderSummary>(items, page.Page, page.PageSize, stuck.Count);
    }

    public async Task<StuckOrderSummary?> FindStuckAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var order = OrderRow.All(_dbContext).Where(row => row.Order.Id == orderId);
        var stuck = await JudgeAsync(order, now, cancellationToken);

        return (await StuckRowsAsync(stuck, now, cancellationToken)).SingleOrDefault();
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
                FailureNote = row.Delivery == null ? null : row.Delivery.FailureReason,
                ResolutionOutcome = row.Delivery == null ? null : row.Delivery.ResolutionOutcome,
                ResolutionNote = row.Delivery == null ? null : row.Delivery.ResolutionNote,
                ResolvedAt = row.Delivery == null ? null : row.Delivery.ResolvedAt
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
            failed ? row.FailureNote : row.ReasonNote,
            row.ResolutionOutcome is { } outcome
                ? new AdminOrderResolution(outcome, row.ResolutionNote, row.ResolvedAt!.Value)
                : null);
    }

    // The rows of these Stuck Orders as the list shows them, in the order given.
    private async Task<IReadOnlyList<StuckOrderSummary>> StuckRowsAsync(
        IReadOnlyList<StuckOrder> stuck, DateTime now, CancellationToken cancellationToken)
    {
        var ids = stuck.Select(order => order.OrderId).ToList();
        var rows = await Columns(OrderRow.All(_dbContext).Where(row => ids.Contains(row.Order.Id)))
            .ToDictionaryAsync(row => row.Id, cancellationToken);
        var steps = await NewestAdminStepsAsync(ids, cancellationToken);

        // An order deleted since it was judged has no row.
        return stuck
            .Where(order => rows.ContainsKey(order.OrderId))
            .Select(order => new StuckOrderSummary(
                Summary(rows[order.OrderId]),
                order.Problem,
                order.WaitingSince,
                order.BeganAt,
                steps.TryGetValue(order.OrderId, out var step) && order.IsHandledAt(now, step.OccurredAt)
                    ? new HandlingAdmin(step.AdminId, step.FullName)
                    : null))
            .ToList()
            .AsReadOnly();
    }

    // The newest entry of the Record by an Admin for each of these orders that has one, in one statement.
    private async Task<IReadOnlyDictionary<int, AdminStep>> NewestAdminStepsAsync(
        IReadOnlyList<int> orderIds, CancellationToken cancellationToken)
    {
        // A deleted Admin is still named, as in the Record.
        var users = _dbContext.Users.IgnoreQueryFilters();

        return await _dbContext.Orders
            .Where(order => orderIds.Contains(order.Id))
            .SelectMany(order => _dbContext.RecordEntries
                .Where(entry => entry.OrderId == order.Id && entry.Actor == RecordActor.Admin)
                .OrderByDescending(entry => entry.OccurredAt)
                .ThenByDescending(entry => entry.Id)
                .Take(1))
            .Select(entry => new AdminStep
            {
                OrderId = entry.OrderId!.Value,
                AdminId = entry.ActorId!.Value,
                OccurredAt = entry.OccurredAt,
                FullName = users.Where(user => user.Id == entry.ActorId).Select(user => user.FullName).First()
            })
            .ToDictionaryAsync(step => step.OrderId, cancellationToken);
    }

    // The Stuck Orders among these, the oldest problem first. Only an order that has not ended, or whose delivery
    // failed and has no Resolution, can be one, so the database leaves out the rest and the domain rule judges what is
    // left. Resolved failures must be left out here too: they grow for ever.
    private async Task<IReadOnlyList<StuckOrder>> JudgeAsync(
        IQueryable<OrderRow> orders, DateTime now, CancellationToken cancellationToken)
    {
        var candidates = OrderRow.In(
            orders,
            CustomerOrderStatus.Placed,
            CustomerOrderStatus.Accepted,
            CustomerOrderStatus.Preparing,
            CustomerOrderStatus.ReadyForPickup,
            CustomerOrderStatus.OnTheWay,
            CustomerOrderStatus.DeliveryFailed)
            .Where(row => row.Delivery == null || row.Delivery.ResolvedAt == null);

        var facts = await candidates
            .Select(row => new StuckOrderFacts
            {
                OrderId = row.Order.Id,
                Fulfillment = row.Fulfillment.Status,
                Delivery = row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status,
                PlacedAt = row.Fulfillment.PlacedAt,
                AcceptanceDeadline = row.Fulfillment.AcceptanceDeadline,
                AcceptedAt = row.Fulfillment.AcceptedAt,
                ReadyAt = row.Fulfillment.ReadyAt,
                // A Release leaves no time on the delivery, so the last one comes from the Record.
                LastReleasedAt = _dbContext.RecordEntries
                    .Where(entry => entry.OrderId == row.Order.Id && entry.Action == RecordAction.DeliveryReleased)
                    .Max(entry => (DateTime?)entry.OccurredAt),
                AssignedAt = row.Delivery == null ? null : row.Delivery.AssignedAt,
                ArrivedAtRestaurantAt = row.Delivery == null ? null : row.Delivery.ArrivedAtRestaurantAt,
                PickedUpAt = row.Delivery == null ? null : row.Delivery.PickedUpAt,
                FailedAt = row.Delivery == null ? null : row.Delivery.FailedAt,
                ResolvedAt = row.Delivery == null ? null : row.Delivery.ResolvedAt
            })
            .ToListAsync(cancellationToken);

        return facts
            .Select(order => _stuckOrders.Find(order, now))
            .OfType<StuckOrder>()
            .OrderBy(order => order.BeganAt)
            .ThenBy(order => order.OrderId)
            .ToList();
    }

    // The columns of a row in either list of orders.
    private static IQueryable<OrderColumns> Columns(IQueryable<OrderRow> orders) =>
        orders.Select(row => new OrderColumns
        {
            Id = row.Order.Id,
            PlacedAt = row.Fulfillment.PlacedAt,
            FulfillmentStatus = row.Fulfillment.Status,
            DeliveryStatus = row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status,
            Total = row.Order.TotalAmount.Amount,
            RestaurantId = row.Order.RestaurantId,
            RestaurantName = row.Order.RestaurantName,
            CustomerId = row.Order.CustomerId,
            CustomerName = row.Customer.FullName,
            AgentId = row.Delivery == null ? null : row.Delivery.AssignedAgentId,
            AgentName = row.Agent == null ? null : row.Agent.FullName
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

    private async Task<IQueryable<OrderRow>> MatchingAsync(AdminOrderFilter filter, CancellationToken cancellationToken)
    {
        var orders = OrderRow.All(_dbContext);

        if (filter.Status is { } status)
        {
            orders = OrderRow.In(orders, status);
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
            var stuckIds = (await JudgeAsync(OrderRow.All(_dbContext), _clock.UtcNow, cancellationToken))
                .Select(order => order.OrderId)
                .ToList();
            orders = stuck
                ? orders.Where(row => stuckIds.Contains(row.Order.Id))
                : orders.Where(row => !stuckIds.Contains(row.Order.Id));
        }

        return orders;
    }

    private sealed class AdminStep
    {
        public int OrderId { get; init; }
        public int AdminId { get; init; }
        public DateTime OccurredAt { get; init; }
        public required string FullName { get; init; }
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
    }
}
