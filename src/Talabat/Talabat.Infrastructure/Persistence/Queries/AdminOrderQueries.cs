using Microsoft.EntityFrameworkCore;
using Talabat.Application.AdminOrders;
using Talabat.Application.Common.Paging;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>EF Core read side of the Admin's orders: <c>AsNoTracking</c> projections, paged in SQL.</summary>
public sealed class AdminOrderQueries : IAdminOrderQueries
{
    private readonly TalabatDbContext _dbContext;

    public AdminOrderQueries(TalabatDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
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
        var rows = await orders
            .OrderByDescending(row => row.Fulfillment.PlacedAt)
            .ThenByDescending(row => row.Order.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(row => new
            {
                row.Order.Id,
                row.Fulfillment.PlacedAt,
                FulfillmentStatus = row.Fulfillment.Status,
                DeliveryStatus = row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status,
                Total = row.Order.TotalAmount.Amount,
                row.Order.RestaurantId,
                row.Order.RestaurantName,
                row.Order.CustomerId,
                CustomerName = row.Customer.FullName,
                AgentId = row.Delivery == null ? null : row.Delivery.AssignedAgentId,
                AgentName = row.Agent == null ? null : row.Agent.FullName
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new AdminOrderSummary(
                row.Id,
                row.PlacedAt,
                CustomerOrderStatusMapper.StatusOf(row.FulfillmentStatus, row.DeliveryStatus),
                row.Total,
                row.RestaurantId,
                row.RestaurantName,
                row.CustomerId,
                row.CustomerName,
                row.AgentId,
                row.AgentName))
            .ToList()
            .AsReadOnly();

        return new PagedResult<AdminOrderSummary>(items, page.Page, page.PageSize, totalCount);
    }

    public async Task<AdminOrderDetails?> GetAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var row = await Orders()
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
                // The restaurant and its owner are read past the soft-delete filter too (see Orders).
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

    private IQueryable<OrderRow> Matching(AdminOrderFilter filter)
    {
        var orders = Orders();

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

        return orders;
    }

    // One row per order: the order, its fulfillment (one per order), its customer and, left joined, its delivery (none
    // before acceptance) and that delivery's agent (none before a claim). Each read selects only the columns it shows.
    // People are read past the soft-delete filter: a deleted account does not undo an order. EF's IgnoreQueryFilters
    // is query-wide, so the filter is restated by hand for the order, its fulfillment and its delivery.
    private IQueryable<OrderRow> Orders() =>
        from fulfillment in _dbContext.OrderFulfillments.IgnoreQueryFilters().AsNoTracking()
        where !fulfillment.IsDeleted
        join order in _dbContext.Orders.Where(order => !order.IsDeleted) on fulfillment.OrderId equals order.Id
        join customer in _dbContext.Users on order.CustomerId equals customer.Id
        join delivery in _dbContext.Deliveries.Where(delivery => !delivery.IsDeleted)
            on order.Id equals delivery.OrderId into deliveries
        from delivery in deliveries.DefaultIfEmpty()
        join agent in _dbContext.Users on delivery!.AssignedAgentId equals (int?)agent.Id into agents
        from agent in agents.DefaultIfEmpty()
        select new OrderRow
        {
            Fulfillment = fulfillment,
            Order = order,
            Customer = customer,
            Delivery = delivery,
            Agent = agent
        };

    private sealed class OrderRow
    {
        public required OrderFulfillment Fulfillment { get; init; }
        public required Order Order { get; init; }
        public required User Customer { get; init; }
        public Delivery? Delivery { get; init; }
        public User? Agent { get; init; }
    }
}
