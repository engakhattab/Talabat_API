using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Admin.API.Auth;
using Talabat.Admin.API.Contracts.Overview;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.AdminOverview;

namespace Talabat.Admin.API.Controllers;

/// <summary>How the evening stands, at a glance.</summary>
[ApiController]
[Route("api/overview")]
[Tags("Overview")]
[Authorize(Policy = AuthorizationPolicies.AdminAccess)]
[Produces("application/json")]
public sealed class OverviewController : ControllerBase
{
    private readonly GetOverviewHandler _getHandler;

    public OverviewController(GetOverviewHandler getHandler)
    {
        _getHandler = getHandler ?? throw new ArgumentNullException(nameof(getHandler));
    }

    [HttpGet(Name = "GetOverview")]
    [ProducesResponseType<OverviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await _getHandler.Handle(cancellationToken);

        return result.ToActionResult(counts => Ok(OverviewResponse.From(counts)));
    }
}
