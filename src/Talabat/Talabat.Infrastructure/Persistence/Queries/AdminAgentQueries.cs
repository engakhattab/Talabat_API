using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.AdminAgents;
using Talabat.Application.Common.Paging;

namespace Talabat.Infrastructure.Persistence.Queries;

/// <summary>EF Core read side of the Delivery Agents: <c>AsNoTracking</c> projections, paged in SQL.</summary>
public sealed class AdminAgentQueries : IAdminAgentQueries
{
    private readonly TalabatDbContext _dbContext;
    private readonly IClock _clock;

    public AdminAgentQueries(TalabatDbContext dbContext, IClock clock)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<PagedResult<AdminAgentSummary>> BrowseAsync(
        bool? free,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        // Only an approved agent has an Availability, and the soft-delete filter leaves out the deleted.
        var agents = _dbContext.Users.AsNoTracking().Where(user => user.DeliveryAgentStatus != null);

        if (free is { } wanted)
        {
            var freeIds = await FreeAgents.IdsAsync(_dbContext, _clock, cancellationToken);
            agents = wanted
                ? agents.Where(agent => freeIds.Contains(agent.Id))
                : agents.Where(agent => !freeIds.Contains(agent.Id));
        }

        var totalCount = await agents.CountAsync(cancellationToken);
        var items = await agents
            .Select(agent => new
            {
                Agent = agent,
                LastSeenAt = _dbContext.AvailabilityPeriods
                    .Where(period => period.AgentId == agent.Id && period.EndedAt == null)
                    .Select(period => period.LastSeenAt)
                    .FirstOrDefault()
            })
            // SQL Server puts null last in a descending order, so agents not seen in their open period end the list.
            .OrderByDescending(row => row.LastSeenAt)
            .ThenBy(row => row.Agent.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .Select(row => new AdminAgentSummary(
                row.Agent.Id,
                row.Agent.FullName,
                row.Agent.PhoneNumber,
                row.Agent.Email,
                row.Agent.VehicleType,
                row.Agent.DeliveryAgentStatus!.Value,
                row.LastSeenAt))
            .ToListAsync(cancellationToken);

        return new PagedResult<AdminAgentSummary>(items.AsReadOnly(), page.Page, page.PageSize, totalCount);
    }
}
