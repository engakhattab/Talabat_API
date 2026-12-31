using Talabat.Application.Common.Paging;

namespace Talabat.Application.AdminOrders;

/// <summary>The Admin's read side of the orders (blueprint D9).</summary>
public interface IAdminOrderQueries
{
    /// <summary>Newest placed first; <see cref="PagedResult{T}.TotalCount"/> counts every page.</summary>
    Task<PagedResult<AdminOrderSummary>> BrowseAsync(
        AdminOrderFilter filter,
        PageRequest page,
        CancellationToken cancellationToken = default);

    /// <summary>The Stuck Orders as of now, the oldest problem first, and of equally old ones the lower id first.</summary>
    Task<PagedResult<StuckOrderSummary>> BrowseStuckAsync(
        PageRequest page,
        CancellationToken cancellationToken = default);

    /// <summary>The order's row of the list of Stuck Orders as of now; null when it isn't stuck.</summary>
    Task<StuckOrderSummary?> FindStuckAsync(int orderId, CancellationToken cancellationToken = default);

    /// <summary>Null when there is no such order, or it was deleted.</summary>
    Task<AdminOrderDetails?> GetAsync(int orderId, CancellationToken cancellationToken = default);
}
