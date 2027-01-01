using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Admin.API.Auth;
using Talabat.Admin.API.Contracts.Orders;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.Abstractions;
using Talabat.Application.AdminOrders;
using Talabat.Application.Common.Paging;
using Talabat.Application.DeliveryAgents.EndDeliveryForAgent;
using Talabat.Application.DeliveryAgents.ProgressRelease;
using Talabat.Application.DeliveryAgents.SendAgent;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.AcceptOrder;
using Talabat.Application.Fulfillment.MarkReady;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Application.Fulfillment.RejectOrder;
using Talabat.Application.Fulfillment.StartPreparing;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Controllers;

/// <summary>
/// The orders as an Admin sees them, and the steps an Admin takes on behalf of a restaurant (design D11) or a Delivery
/// Agent (spec 014 "Acting for others").
/// </summary>
[ApiController]
[Route("api/orders")]
[Tags("Orders")]
[Authorize(Policy = AuthorizationPolicies.AdminAccess)]
[Produces("application/json")]
public sealed class OrdersController : ControllerBase
{
    private readonly ICurrentUser _currentUser;
    private readonly AcceptOrderHandler _acceptHandler;
    private readonly StartPreparingHandler _startPreparingHandler;
    private readonly MarkReadyHandler _markReadyHandler;
    private readonly RejectOrderHandler _rejectHandler;
    private readonly ReleaseDeliveryHandler _releaseDeliveryHandler;
    private readonly CancelFulfillmentHandler _cancelHandler;
    private readonly BrowseOrdersHandler _browseHandler;
    private readonly BrowseStuckOrdersHandler _browseStuckHandler;
    private readonly GetOrderForAdminHandler _getHandler;
    private readonly TakeHandlingHandler _takeHandlingHandler;
    private readonly SendAgentHandler _sendAgentHandler;
    private readonly EndDeliveryForAgentHandler _endDeliveryHandler;
    private readonly ResolveDeliveryHandler _resolveHandler;

    public OrdersController(
        ICurrentUser currentUser,
        AcceptOrderHandler acceptHandler,
        StartPreparingHandler startPreparingHandler,
        MarkReadyHandler markReadyHandler,
        RejectOrderHandler rejectHandler,
        ReleaseDeliveryHandler releaseDeliveryHandler,
        CancelFulfillmentHandler cancelHandler,
        BrowseOrdersHandler browseHandler,
        BrowseStuckOrdersHandler browseStuckHandler,
        GetOrderForAdminHandler getHandler,
        TakeHandlingHandler takeHandlingHandler,
        SendAgentHandler sendAgentHandler,
        EndDeliveryForAgentHandler endDeliveryHandler,
        ResolveDeliveryHandler resolveHandler)
    {
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _acceptHandler = acceptHandler ?? throw new ArgumentNullException(nameof(acceptHandler));
        _startPreparingHandler = startPreparingHandler ?? throw new ArgumentNullException(nameof(startPreparingHandler));
        _markReadyHandler = markReadyHandler ?? throw new ArgumentNullException(nameof(markReadyHandler));
        _rejectHandler = rejectHandler ?? throw new ArgumentNullException(nameof(rejectHandler));
        _releaseDeliveryHandler = releaseDeliveryHandler ?? throw new ArgumentNullException(nameof(releaseDeliveryHandler));
        _cancelHandler = cancelHandler ?? throw new ArgumentNullException(nameof(cancelHandler));
        _browseHandler = browseHandler ?? throw new ArgumentNullException(nameof(browseHandler));
        _browseStuckHandler = browseStuckHandler ?? throw new ArgumentNullException(nameof(browseStuckHandler));
        _getHandler = getHandler ?? throw new ArgumentNullException(nameof(getHandler));
        _takeHandlingHandler = takeHandlingHandler ?? throw new ArgumentNullException(nameof(takeHandlingHandler));
        _sendAgentHandler = sendAgentHandler ?? throw new ArgumentNullException(nameof(sendAgentHandler));
        _endDeliveryHandler = endDeliveryHandler ?? throw new ArgumentNullException(nameof(endDeliveryHandler));
        _resolveHandler = resolveHandler ?? throw new ArgumentNullException(nameof(resolveHandler));
    }

    [HttpGet(Name = "BrowseOrders")]
    [ProducesResponseType<OrderPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Browse(
        [FromQuery] CustomerOrderStatus? status = null,
        [FromQuery] int? restaurantId = null,
        [FromQuery] int? agentId = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] bool? stuck = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PageRequest.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await _browseHandler.Handle(
            new AdminOrderFilter(status, restaurantId, agentId, from, to, stuck),
            new PageRequest(page, pageSize),
            cancellationToken);

        return result.ToActionResult(orders => Ok(new OrderPageResponse(
            orders.Items.Select(OrderSummaryResponse.From).ToList(),
            orders.Page,
            orders.PageSize,
            orders.TotalCount)));
    }

    /// <summary>The orders that need a person, the oldest problem first. Worked out on each read.</summary>
    [HttpGet("stuck", Name = "BrowseStuckOrders")]
    [ProducesResponseType<StuckOrderPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> BrowseStuck(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PageRequest.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await _browseStuckHandler.Handle(new PageRequest(page, pageSize), cancellationToken);

        return result.ToActionResult(orders => Ok(new StuckOrderPageResponse(
            orders.Items.Select(StuckOrderSummaryResponse.From).ToList(),
            orders.Page,
            orders.PageSize,
            orders.TotalCount)));
    }

    [HttpGet("{orderId:int}", Name = "GetOrder")]
    [ProducesResponseType<OrderDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int orderId, CancellationToken cancellationToken)
    {
        var result = await _getHandler.Handle(orderId, cancellationToken);

        return result.ToActionResult(found => Ok(OrderDetailsResponse.From(found)));
    }

    /// <summary>
    /// Takes a Stuck Order: the list shows this Admin as Handling it. It stops no other Admin from acting. Taking one
    /// that another Admin is Handling needs <c>takeOverFromId</c>.
    /// </summary>
    [HttpPost("{orderId:int}/handling", Name = "TakeHandling")]
    [ProducesResponseType<TakeHandlingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> TakeHandling(
        int orderId,
        TakeHandlingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _takeHandlingHandler.Handle(
            new TakeHandlingCommand(orderId, adminId, request.TakeOverFromId),
            cancellationToken);

        return result.ToActionResult(taken => Ok(new TakeHandlingResponse(taken.OrderId, taken.TakenAt)));
    }

    [HttpPost("{orderId:int}/accept", Name = "AcceptOrder")]
    [ProducesResponseType<AcceptOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Accept(int orderId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _acceptHandler.Handle(
            new AcceptOrderCommand(orderId, new FulfillmentActor.Admin(adminId)),
            cancellationToken);

        return result.ToActionResult(accepted => Ok(new AcceptOrderResponse(
            accepted.OrderId,
            OrderFulfillmentStatus.Accepted.ToString(),
            accepted.DeliveryId,
            accepted.AcceptedAt)));
    }

    /// <summary>
    /// Rejects an order the restaurant has not accepted, with a reject reason code (design D2, D13). The recorded
    /// action is the restaurant's rejection; an Admin acts on its behalf (D11).
    /// </summary>
    [HttpPost("{orderId:int}/reject", Name = "RejectOrder")]
    [ProducesResponseType<RejectOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(
        int orderId,
        RejectOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _rejectHandler.Handle(
            new RejectOrderCommand(orderId, new FulfillmentActor.Admin(adminId), request.ReasonCode, request.Note),
            cancellationToken);

        return result.ToActionResult(rejected => Ok(new RejectOrderResponse(
            rejected.OrderId,
            OrderFulfillmentStatus.Rejected.ToString(),
            rejected.ReasonCode,
            rejected.RejectedAt)));
    }

    /// <summary>
    /// Cancels an order before hand-over (design D7). The recorded actor is always Admin, also on a restaurant's
    /// behalf (Q18); the order's delivery is cancelled and an assigned agent becomes Available in the same transaction.
    /// </summary>
    [HttpPost("{orderId:int}/cancel", Name = "CancelOrder")]
    [ProducesResponseType<CancelOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(
        int orderId,
        CancelOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _cancelHandler.Handle(
            new CancelFulfillmentCommand(orderId, new FulfillmentActor.Admin(adminId), request.ReasonCode, request.Note),
            cancellationToken);

        return result.ToActionResult(cancelled => Ok(new CancelOrderResponse(
            cancelled.OrderId,
            OrderFulfillmentStatus.Cancelled.ToString(),
            cancelled.CancelledBy,
            cancelled.ReasonCode,
            cancelled.CancelledAt)));
    }

    [HttpPost("{orderId:int}/start-preparing", Name = "StartPreparingOrder")]
    [ProducesResponseType<StartPreparingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> StartPreparing(int orderId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _startPreparingHandler.Handle(
            new StartPreparingCommand(orderId, new FulfillmentActor.Admin(adminId)),
            cancellationToken);

        return result.ToActionResult(preparing => Ok(new StartPreparingResponse(
            preparing.OrderId,
            OrderFulfillmentStatus.Preparing.ToString(),
            preparing.PreparingAt)));
    }

    [HttpPost("{orderId:int}/mark-ready", Name = "MarkOrderReady")]
    [ProducesResponseType<MarkReadyResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> MarkReady(int orderId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _markReadyHandler.Handle(
            new MarkReadyCommand(orderId, new FulfillmentActor.Admin(adminId)),
            cancellationToken);

        return result.ToActionResult(ready => Ok(new MarkReadyResponse(
            ready.OrderId,
            OrderFulfillmentStatus.ReadyForPickup.ToString(),
            ready.ReadyAt)));
    }

    /// <summary>
    /// Releases the order's delivery on behalf of an unresponsive agent (design D6, Q3): the delivery returns to the
    /// queue and the agent becomes Available. Allowed only before pickup.
    /// </summary>
    [HttpPost("{orderId:int}/release-agent", Name = "ReleaseOrderAgent")]
    [ProducesResponseType<ReleaseAgentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReleaseAgent(int orderId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _releaseDeliveryHandler.Handle(
            new ReleaseDeliveryCommand.ByAdmin(orderId, adminId),
            cancellationToken);

        return result.ToActionResult(released => Ok(new ReleaseAgentResponse(
            released.OrderId,
            released.DeliveryId,
            released.ReleasedAgentId,
            DeliveryStatus.PendingAssignment.ToString())));
    }

    /// <summary>
    /// Sends an agent to the order's delivery, releasing in the same step the holder named in <c>releaseAgentId</c>.
    /// The agent isn't asked, and can still release it. Only an Available agent seen in the last 15 minutes can be
    /// sent.
    /// </summary>
    [HttpPost("{orderId:int}/send-agent", Name = "SendAgent")]
    [ProducesResponseType<SendAgentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SendAgent(
        int orderId,
        SendAgentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _sendAgentHandler.Handle(
            new SendAgentCommand(orderId, adminId, request.AgentId, request.ReleaseAgentId),
            cancellationToken);

        return result.ToActionResult(sent => Ok(new SendAgentResponse(
            sent.OrderId,
            sent.DeliveryId,
            sent.AgentId,
            sent.ReleasedAgentId,
            DeliveryStatus.Assigned.ToString())));
    }

    /// <summary>
    /// Reports the order's delivery as failed on behalf of an agent who can't: it ends and the agent becomes
    /// Available. Allowed only after pickup. The reason code and a note are required.
    /// </summary>
    [HttpPost("{orderId:int}/fail-delivery", Name = "FailDelivery")]
    [ProducesResponseType<FailDeliveryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> FailDelivery(
        int orderId,
        FailDeliveryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _endDeliveryHandler.Handle(
            new EndDeliveryForAgentCommand.Failed(orderId, adminId, request.ReasonCode, request.Note),
            cancellationToken);

        return result.ToActionResult(failed => Ok(new FailDeliveryResponse(
            failed.OrderId,
            failed.DeliveryId,
            failed.AgentId,
            DeliveryStatus.Failed.ToString(),
            request.ReasonCode,
            failed.EndedAt)));
    }

    /// <summary>
    /// Marks the order delivered on behalf of an agent who can't: the delivery ends and the agent becomes Available.
    /// Allowed only after pickup. A note is required.
    /// </summary>
    [HttpPost("{orderId:int}/deliver", Name = "DeliverOrder")]
    [ProducesResponseType<DeliverOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Deliver(
        int orderId,
        DeliverOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _endDeliveryHandler.Handle(
            new EndDeliveryForAgentCommand.Delivered(orderId, adminId, request.Note),
            cancellationToken);

        return result.ToActionResult(delivered => Ok(new DeliverOrderResponse(
            delivered.OrderId,
            delivered.DeliveryId,
            delivered.AgentId,
            DeliveryStatus.Delivered.ToString(),
            delivered.EndedAt)));
    }

    /// <summary>
    /// Records how a failed delivery was settled. There is one Resolution per failure and nothing changes it; the
    /// delivery stays Failed and the order leaves the Stuck Orders. A note is required for <c>Other</c>.
    /// </summary>
    [HttpPost("{orderId:int}/resolution", Name = "RecordResolution")]
    [ProducesResponseType<RecordResolutionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RecordResolution(
        int orderId,
        RecordResolutionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_currentUser.UserId is not { } adminId)
        {
            return Forbid();
        }

        var result = await _resolveHandler.Handle(
            new ResolveDeliveryCommand(orderId, adminId, request.Outcome, request.Note),
            cancellationToken);

        return result.ToActionResult(resolved => Ok(new RecordResolutionResponse(
            resolved.OrderId,
            resolved.DeliveryId,
            resolved.Outcome,
            resolved.Note,
            resolved.ResolvedAt)));
    }
}
