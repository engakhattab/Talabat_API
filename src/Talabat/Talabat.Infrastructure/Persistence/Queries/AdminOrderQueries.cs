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
