using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Admin.API.Auth;
using Talabat.Admin.API.Contracts.RecordEntries;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.Common.Paging;
using Talabat.Application.RecordEntries;
using Talabat.Domain.Aggregates.RecordEntries;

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
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Browse(
        [FromQuery] int? personId = null,
        [FromQuery] int? orderId = null,
        [FromQuery] int? restaurantId = null,
        [FromQuery] RecordAction? action = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PageRequest.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await _browse.Handle(
            new RecordFilter(personId, orderId, restaurantId, action, from, to),
            new PageRequest(page, pageSize),
            cancellationToken);

        return result.ToActionResult(entries => Ok(new RecordPageResponse(
            entries.Items.Select(Map).ToList(),
            entries.Page,
            entries.PageSize,
            entries.TotalCount)));
    }

    private static RecordEntryResponse Map(RecordEntryDto entry) =>
        new(
            entry.Id,
            entry.OccurredAt,
            entry.Actor,
            entry.ActorId,
            entry.ActorName,
            entry.Action,
            entry.OrderId,
            entry.DeliveryId,
            entry.RestaurantId,
            entry.RestaurantName,
            entry.PersonId,
            entry.PersonName,
            entry.ReasonCode,
            entry.Note);
}
