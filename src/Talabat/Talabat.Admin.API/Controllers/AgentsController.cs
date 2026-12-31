using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Admin.API.Auth;
using Talabat.Admin.API.Contracts.Agents;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.AdminAgents;
using Talabat.Application.Common.Paging;

namespace Talabat.Admin.API.Controllers;

/// <summary>The Delivery Agents as an Admin sees them.</summary>
[ApiController]
[Route("api/agents")]
[Tags("Agents")]
[Authorize(Policy = AuthorizationPolicies.AdminAccess)]
[Produces("application/json")]
public sealed class AgentsController : ControllerBase
{
    private readonly BrowseAgentsHandler _browseHandler;

    public AgentsController(BrowseAgentsHandler browseHandler)
    {
        _browseHandler = browseHandler ?? throw new ArgumentNullException(nameof(browseHandler));
    }

    /// <summary>
    /// The approved agents, the most recently seen first. <c>free=true</c> keeps those who can be sent an order now.
    /// </summary>
    [HttpGet(Name = "BrowseAgents")]
    [ProducesResponseType<AgentPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Browse(
        [FromQuery] bool? free = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PageRequest.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await _browseHandler.Handle(free, new PageRequest(page, pageSize), cancellationToken);

        return result.ToActionResult(agents => Ok(new AgentPageResponse(
            agents.Items.Select(AgentSummaryResponse.From).ToList(),
            agents.Page,
            agents.PageSize,
            agents.TotalCount)));
    }
}
