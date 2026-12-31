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
}
