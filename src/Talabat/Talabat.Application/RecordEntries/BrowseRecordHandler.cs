using Talabat.Application.Common.Paging;
using Talabat.Application.Common.Results;

namespace Talabat.Application.RecordEntries;

/// <summary>A page of the Record.</summary>
public sealed class BrowseRecordHandler
{
    private readonly IRecordQueries _queries;

    public BrowseRecordHandler(IRecordQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<PagedResult<RecordEntryDto>>> Handle(
        RecordFilter filter,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        // A number outside the enum binds as an action too; it is refused like an unknown name.
        if (filter.Action is { } action && !Enum.IsDefined(action))
        {
            return UseCaseResult<PagedResult<RecordEntryDto>>.Failure(new ApplicationError(
                ApplicationErrorCodes.ValidationFailed,
                ApplicationErrorCategory.Validation,
                "Unknown Record action."));
        }

        var inUtc = filter with { From = AsUtc(filter.From), To = AsUtc(filter.To) };

        return UseCaseResult<PagedResult<RecordEntryDto>>.Success(
            await _queries.BrowseAsync(inUtc, page, cancellationToken));
    }

    /// <summary>A time given without an offset counts as UTC.</summary>
    private static DateTime? AsUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Unspecified } unspecified => DateTime.SpecifyKind(unspecified, DateTimeKind.Utc),
        { } other => other.ToUniversalTime()
    };
}
