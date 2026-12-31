using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.AdminOverview;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>EF Core read side of Tonight's counts: counted in SQL, except who is free, which the domain decides.</summary>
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

        // The open Available periods are only those of the agents on shift. The domain says which of them are free.
        var openPeriods = await _dbContext.AvailabilityPeriods
            .AsNoTracking()
            .Where(period => period.EndedAt == null
                && period.State == DeliveryAgentStatus.Available
                && _dbContext.Users.Any(agent => agent.Id == period.AgentId))
            .ToListAsync(cancellationToken);
        var now = _clock.UtcNow;
        var free = openPeriods.Count(period => period.IsFreeAt(now));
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

        // Ended orders are left out by the database, because there are ever more of them.
        var moving = OrderRow.In(
            OrderRow.All(_dbContext),
            CustomerOrderStatus.Placed,
            CustomerOrderStatus.Accepted,
            CustomerOrderStatus.Preparing,
            CustomerOrderStatus.ReadyForPickup,
            CustomerOrderStatus.OnTheWay);
        var counts = await moving
            .Select(row => new
            {
                Fulfillment = row.Fulfillment.Status,
                Delivery = row.Delivery == null ? (DeliveryStatus?)null : row.Delivery.Status
            })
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
