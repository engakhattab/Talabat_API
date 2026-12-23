using Microsoft.EntityFrameworkCore;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Interfaces;

namespace Talabat.Infrastructure.Persistence.Repositories;

public sealed class DeliveryRepository : IDeliveryRepository
{
    private readonly TalabatDbContext _dbContext;

    public DeliveryRepository(TalabatDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public Task<Delivery?> GetByIdAsync(
        int deliveryId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Deliveries
            .SingleOrDefaultAsync(delivery => delivery.Id == deliveryId, cancellationToken);
    }

    public Task<Delivery?> GetByIdForAgentAsync(
        int deliveryId,
        int agentId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Deliveries
            .SingleOrDefaultAsync(
                delivery => delivery.Id == deliveryId && delivery.AssignedAgentId == agentId,
                cancellationToken);
    }

    public Task<Delivery?> GetByOrderIdAsync(
        int orderId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Deliveries
            .SingleOrDefaultAsync(delivery => delivery.OrderId == orderId, cancellationToken);
    }

    public async Task<IReadOnlyCollection<Delivery>> GetByOrderIdsAsync(
        IReadOnlyCollection<int> orderIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderIds);

        return await _dbContext.Deliveries
            .AsNoTracking()
            .Where(delivery => orderIds.Contains(delivery.OrderId))
            .ToListAsync(cancellationToken);
    }

    public Task<Delivery?> GetActiveByAgentIdAsync(
        int agentId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Deliveries
            .SingleOrDefaultAsync(
                delivery => delivery.AssignedAgentId == agentId
                    && (delivery.Status == DeliveryStatus.Assigned
                        || delivery.Status == DeliveryStatus.ArrivedAtRestaurant
                        || delivery.Status == DeliveryStatus.PickedUp
                        || delivery.Status == DeliveryStatus.OutForDelivery),
                cancellationToken);
    }

    public async Task<IReadOnlyCollection<Delivery>> GetPendingAssignmentAsync(
        CancellationToken cancellationToken = default)
    {
        // Ready food first, then the rest; each group oldest first (Phase 6b D20). Sorted in SQL so a page, if the
        // queue is ever paged, cuts the same order. The fulfillment is left joined: a delivery without one is still
        // returned, and the handler reports the broken invariant instead of hiding the delivery.
        return await (
                from delivery in _dbContext.Deliveries.AsNoTracking()
                where delivery.Status == DeliveryStatus.PendingAssignment
                join fulfillment in _dbContext.OrderFulfillments.AsNoTracking()
                    on delivery.OrderId equals fulfillment.OrderId into fulfillments
                from fulfillment in fulfillments.DefaultIfEmpty()
                orderby fulfillment != null && fulfillment.Status == OrderFulfillmentStatus.ReadyForPickup ? 0 : 1,
                    delivery.CreatedAt,
                    delivery.Id
                select delivery)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<Delivery>> GetAssignedToAgentAsync(
        int agentId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.AssignedAgentId == agentId)
            .OrderByDescending(delivery => delivery.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(
        Delivery delivery,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        await _dbContext.Deliveries.AddAsync(delivery, cancellationToken);
    }

    public void Update(Delivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        _dbContext.Deliveries.Update(delivery);
    }
}
