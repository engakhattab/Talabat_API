using Talabat.Application.Common.Results;

namespace Talabat.Application.AdminOverview;

/// <summary>Tonight's counts, for an Admin.</summary>
public sealed class GetOverviewHandler
{
    private readonly IAdminOverviewQueries _queries;

    public GetOverviewHandler(IAdminOverviewQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<TonightsCounts>> Handle(CancellationToken cancellationToken = default) =>
        UseCaseResult<TonightsCounts>.Success(await _queries.GetAsync(cancellationToken));
}
