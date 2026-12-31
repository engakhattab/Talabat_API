using Talabat.Application.Common.Paging;

namespace Talabat.Application.RecordEntries;

/// <summary>The read side of the Record (blueprint D9).</summary>
public interface IRecordQueries
{
    /// <summary>Newest first; <see cref="PagedResult{T}.TotalCount"/> counts every page.</summary>
    Task<PagedResult<RecordEntryDto>> BrowseAsync(
        RecordFilter filter,
        PageRequest page,
        CancellationToken cancellationToken = default);

    /// <summary>All of one order's entries, newest first.</summary>
    Task<IReadOnlyList<RecordEntryDto>> GetForOrderAsync(
        int orderId,
        CancellationToken cancellationToken = default);
}
