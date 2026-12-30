using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Admin.API.Auth;
using Talabat.Admin.API.Contracts.RecordEntries;
using Talabat.Application.Common.Paging;
using Talabat.Application.RecordEntries;

namespace Talabat.Admin.API.Controllers;

/// <summary>The Record: every Admin action, and every claim and release of a delivery. Read only.</summary>
[ApiController]
[Route("api/record")]
[Tags("Record")]
[Authorize(Policy = AuthorizationPolicies.AdminAccess)]
[Produces("application/json")]
public sealed class RecordController : ControllerBase
{
    private readonly BrowseRecordHandler _browse;

    public RecordController(BrowseRecordHandler browse)
    {
        _browse = browse ?? throw new ArgumentNullException(nameof(browse));
    }

    [HttpGet(Name = "BrowseRecord")]
    [ProducesResponseType<RecordPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Browse(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PageRequest.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var entries = await _browse.Handle(new PageRequest(page, pageSize), cancellationToken);

        return Ok(new RecordPageResponse(
            entries.Items.Select(Map).ToList(),
            entries.Page,
            entries.PageSize,
            entries.TotalCount));
    }

    private static RecordEntryResponse Map(RecordEntryDto entry) =>
        new(
            entry.Id,
            entry.OccurredAt,
            entry.Actor,
            entry.ActorId,
            entry.Action,
            entry.OrderId,
            entry.DeliveryId,
            entry.RestaurantId,
            entry.PersonId,
            entry.ReasonCode,
            entry.Note);
}
