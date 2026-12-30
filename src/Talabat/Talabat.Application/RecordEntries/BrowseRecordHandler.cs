using Talabat.Application.Common.Paging;

namespace Talabat.Application.RecordEntries;

/// <summary>A page of the Record.</summary>
public sealed class BrowseRecordHandler
{
    private readonly IRecordQueries _queries;

    public BrowseRecordHandler(IRecordQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public Task<PagedResult<RecordEntryDto>> Handle(PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        return _queries.BrowseAsync(page, cancellationToken);
    }
}
