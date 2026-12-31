using Talabat.Domain.Aggregates.Ordering;

namespace Talabat.Domain.Interfaces;

public interface IOrderRepository
{
    /// <summary>
    /// Makes the others who lock this order wait until the running transaction ends. False when there is no such order.
    /// </summary>
    Task<bool> LockAsync(int orderId, CancellationToken cancellationToken = default);

    Task<Order?> GetByIdAsync(
        int orderId,
        CancellationToken cancellationToken = default);

    /// <summary>The orders with these ids, lines included, in no particular order; missing ids are skipped.</summary>
    Task<IReadOnlyCollection<Order>> GetByIdsAsync(
        IReadOnlyCollection<int> orderIds,
        CancellationToken cancellationToken = default);

    Task<Order?> GetByIdForCustomerAsync(
        int orderId,
        int customerId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<Order>> GetByCustomerIdAsync(
        int customerId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyCollection<Order> Items, int TotalCount)> GetPageByCustomerIdAsync(
        int customerId,
        int skip,
        int take,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        Order order,
        CancellationToken cancellationToken = default);
}
