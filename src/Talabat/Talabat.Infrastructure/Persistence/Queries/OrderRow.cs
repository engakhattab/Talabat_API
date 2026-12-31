using Microsoft.EntityFrameworkCore;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>
/// One order with everything it is read with: its fulfillment (one per order), its customer, its delivery (none before
/// acceptance) and that delivery's agent (none before a claim). A read starts from <see cref="All"/>, filters it and
/// selects only the columns it shows; no row is ever materialized whole.
/// </summary>
internal sealed class OrderRow
{
    public required OrderFulfillment Fulfillment { get; init; }
    public required Order Order { get; init; }
    public required User Customer { get; init; }
    public Delivery? Delivery { get; init; }
    public User? Agent { get; init; }

    /// <summary>
    /// Every order that is not deleted. People are read past the soft-delete filter: a deleted account does not undo an
    /// order. EF's <c>IgnoreQueryFilters</c> is query-wide, so the filter is restated by hand for the order, its
    /// fulfillment and its delivery; a caller that joins another table has to restate it for that table.
    /// </summary>
    public static IQueryable<OrderRow> All(TalabatDbContext dbContext) =>
        from fulfillment in dbContext.OrderFulfillments.IgnoreQueryFilters().AsNoTracking()
        where !fulfillment.IsDeleted
        join order in dbContext.Orders.Where(order => !order.IsDeleted) on fulfillment.OrderId equals order.Id
        join customer in dbContext.Users on order.CustomerId equals customer.Id
        join delivery in dbContext.Deliveries.Where(delivery => !delivery.IsDeleted)
            on order.Id equals delivery.OrderId into deliveries
        from delivery in deliveries.DefaultIfEmpty()
        join agent in dbContext.Users on delivery!.AssignedAgentId equals (int?)agent.Id into agents
        from agent in agents.DefaultIfEmpty()
        select new OrderRow
        {
            Fulfillment = fulfillment,
            Order = order,
            Customer = customer,
            Delivery = delivery,
            Agent = agent
        };

    /// <summary>
    /// Narrows <paramref name="orders"/> to the stored statuses behind these customer statuses, so the database leaves
    /// out the others. Exact for one status. For several it may let through a pair no lifecycle allows, never too little.
    /// </summary>
    public static IQueryable<OrderRow> In(IQueryable<OrderRow> orders, params CustomerOrderStatus[] statuses)
    {
        var stages = statuses.Select(CustomerOrderStatusMapper.StagesOf).ToList();
        var fulfillments = stages.Select(stage => stage.Fulfillment).Distinct().ToList();
        var deliveries = stages.SelectMany(stage => stage.Deliveries).Distinct().ToList();

        return orders.Where(row => fulfillments.Contains(row.Fulfillment.Status)
            && deliveries.Contains(row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status));
    }
}
