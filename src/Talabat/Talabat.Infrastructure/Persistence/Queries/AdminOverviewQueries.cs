using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.AdminOverview;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>EF Core read side of Tonight's counts: each is counted in SQL.</summary>
public sealed class AdminOverviewQueries : IAdminOverviewQueries
{
    private readonly TalabatDbContext _dbContext;
    private readonly IClock _clock;

    public AdminOverviewQueries(TalabatDbContext dbContext, IClock clock)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<TonightsCounts> GetAsync(CancellationToken cancellationToken = default)
    {
        var ordersMoving = await CountOrdersMovingAsync(cancellationToken);

        // Seen is the agent's own app asking, so an Available agent nobody has seen in this period isn't free.
        var seenSince = _clock.UtcNow - AvailabilityPeriod.LongestAbsence;
        var free = await (
            from agent in _dbContext.Users
            join period in _dbContext.AvailabilityPeriods on agent.Id equals period.AgentId
            where agent.DeliveryAgentStatus == DeliveryAgentStatus.Available
                && period.EndedAt == null
                && period.LastSeenAt >= seenSince
            select agent.Id).CountAsync(cancellationToken);
        var onTheRoad = await _dbContext.Users
            .CountAsync(agent => agent.DeliveryAgentStatus == DeliveryAgentStatus.Busy, cancellationToken);
        var applicantsWaiting = await _dbContext.Users
            .CountAsync(user => user.AgentApprovalStatus == AgentApprovalStatus.PendingApproval, cancellationToken);

        return new TonightsCounts(ordersMoving, new AgentCounts(free, onTheRoad), applicantsWaiting);
    }

    private async Task<OrdersMovingCounts> CountOrdersMovingAsync(CancellationToken cancellationToken)
    {
        var placed = CustomerOrderStatusMapper.StagesOf(CustomerOrderStatus.Placed);
        var accepted = CustomerOrderStatusMapper.StagesOf(CustomerOrderStatus.Accepted);
        var preparing = CustomerOrderStatusMapper.StagesOf(CustomerOrderStatus.Preparing);
        var ready = CustomerOrderStatusMapper.StagesOf(CustomerOrderStatus.ReadyForPickup);
        var onTheWay = CustomerOrderStatusMapper.StagesOf(CustomerOrderStatus.OnTheWay);
        CustomerOrderStages[] moving = [placed, accepted, preparing, ready, onTheWay];
        var fulfillments = moving.Select(stages => stages.Fulfillment).ToList();
        var deliveries = moving.SelectMany(stages => stages.Deliveries).Distinct().ToList();

        // Ended orders are left out by the database, because there are ever more of them.
        var counts = await OrderRow.All(_dbContext)
            .Select(row => new
            {
                Fulfillment = row.Fulfillment.Status,
                Delivery = row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status
            })
            .Where(order => fulfillments.Contains(order.Fulfillment) && deliveries.Contains(order.Delivery))
            .GroupBy(order => new { order.Fulfillment, order.Delivery })
            .Select(group => new { group.Key.Fulfillment, group.Key.Delivery, Orders = group.Count() })
            .ToListAsync(cancellationToken);

        // A pair no lifecycle allows belongs to no status, so it is not counted.
        int Count(CustomerOrderStages stages) => counts
            .Where(count => count.Fulfillment == stages.Fulfillment && stages.Deliveries.Contains(count.Delivery))
            .Sum(count => count.Orders);

        return new OrdersMovingCounts(
            Count(placed), Count(accepted), Count(preparing), Count(ready), Count(onTheWay));
    }
}
