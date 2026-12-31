namespace Talabat.Application.AdminOverview;

/// <summary>The Admin's read side of Tonight's counts (blueprint D9).</summary>
public interface IAdminOverviewQueries
{
    Task<TonightsCounts> GetAsync(CancellationToken cancellationToken = default);
}
