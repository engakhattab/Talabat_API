using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.Abstractions;
using Talabat.Application.RestaurantOwners.GetOwnedOrder;
using Talabat.Application.RestaurantOwners.OrderCommands;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.RestaurantOwner.API.Auth;
using Talabat.RestaurantOwner.API.Contracts.Orders;

namespace Talabat.RestaurantOwner.API.Controllers;

/// <summary>
/// Order-scoped owner routes, mirroring the Admin host's <c>/api/orders/{orderId}</c>. The order must belong to one of
/// the caller's restaurants; otherwise it does not exist for them (404). The commands run the Admin's fulfillment use
/// cases as the restaurant (spec 013 "Fulfillment commands"), so every lifecycle rule and response shape is the same.
/// </summary>
[ApiController]
[Route("api/owner/orders")]
[Tags("Orders")]
[Authorize(Policy = AuthorizationPolicies.RestaurantOwnerAccess)]
[Produces("application/json")]
public sealed class OrdersController : ControllerBase
{
    private readonly ICurrentUser _currentUser;
    private readonly GetOwnedOrderHandler _getOwnedOrder;
    private readonly OwnerAcceptOrderHandler _accept;
    private readonly OwnerRejectOrderHandler _reject;
    private readonly OwnerStartPreparingHandler _startPreparing;
    private readonly OwnerMarkReadyHandler _markReady;
    private readonly OwnerCancelOrderHandler _cancel;

    public OrdersController(
        ICurrentUser currentUser,
        GetOwnedOrderHandler getOwnedOrder,
        OwnerAcceptOrderHandler accept,
        OwnerRejectOrderHandler reject,
        OwnerStartPreparingHandler startPreparing,
        OwnerMarkReadyHandler markReady,
        OwnerCancelOrderHandler cancel)
    {
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _getOwnedOrder = getOwnedOrder ?? throw new ArgumentNullException(nameof(getOwnedOrder));
        _accept = accept ?? throw new ArgumentNullException(nameof(accept));
        _reject = reject ?? throw new ArgumentNullException(nameof(reject));
        _startPreparing = startPreparing ?? throw new ArgumentNullException(nameof(startPreparing));
        _markReady = markReady ?? throw new ArgumentNullException(nameof(markReady));
        _cancel = cancel ?? throw new ArgumentNullException(nameof(cancel));
    }

    [HttpGet("{orderId:int}", Name = "GetOwnedOrder")]
    [ProducesResponseType<OwnerOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOwnedOrder(int orderId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _getOwnedOrder.Handle(new GetOwnedOrderQuery(ownerId, orderId), cancellationToken);
        return result.ToActionResult(order => Ok(order.ToResponse()));
    }

    /// <summary>Accepts an order awaiting the restaurant; its delivery is created and offered to Delivery Agents.</summary>
    [HttpPost("{orderId:int}/accept", Name = "AcceptOrder")]
    [ProducesResponseType<AcceptOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Accept(int orderId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _accept.Handle(new OwnerAcceptOrderCommand(ownerId, orderId), cancellationToken);
        return result.ToActionResult(accepted => Ok(new AcceptOrderResponse(
            accepted.OrderId,
            OrderFulfillmentStatus.Accepted.ToString(),
            accepted.DeliveryId,
            accepted.AcceptedAt)));
    }

    /// <summary>Rejects an order awaiting the restaurant, with a reject reason code (design D2, D13).</summary>
    [HttpPost("{orderId:int}/reject", Name = "RejectOrder")]
    [ProducesResponseType<RejectOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(int orderId, RejectOrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _reject.Handle(
            new OwnerRejectOrderCommand(ownerId, orderId, request.ReasonCode, request.Note),
            cancellationToken);
        return result.ToActionResult(rejected => Ok(new RejectOrderResponse(
            rejected.OrderId,
            OrderFulfillmentStatus.Rejected.ToString(),
            rejected.ReasonCode,
            rejected.RejectedAt)));
    }

    [HttpPost("{orderId:int}/start-preparing", Name = "StartPreparingOrder")]
    [ProducesResponseType<StartPreparingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> StartPreparing(int orderId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _startPreparing.Handle(new OwnerStartPreparingCommand(ownerId, orderId), cancellationToken);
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
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _markReady.Handle(new OwnerMarkReadyCommand(ownerId, orderId), cancellationToken);
        return result.ToActionResult(ready => Ok(new MarkReadyResponse(
            ready.OrderId,
            OrderFulfillmentStatus.ReadyForPickup.ToString(),
            ready.ReadyAt)));
    }

    /// <summary>
    /// Cancels an accepted order before the Hand-over, with a restaurant cancellation reason code (design D7, D13).
    /// The recorded actor is the restaurant; the order's delivery is cancelled and a claimed Delivery Agent becomes
    /// Available in the same transaction. After the Hand-over: 409 OrderNoLongerCancellable.
    /// </summary>
    [HttpPost("{orderId:int}/cancel", Name = "CancelOrder")]
    [ProducesResponseType<CancelOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(int orderId, CancelOrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _cancel.Handle(
            new OwnerCancelOrderCommand(ownerId, orderId, request.ReasonCode, request.Note),
            cancellationToken);
        return result.ToActionResult(cancelled => Ok(new CancelOrderResponse(
            cancelled.OrderId,
            OrderFulfillmentStatus.Cancelled.ToString(),
            cancelled.CancelledBy,
            cancelled.ReasonCode,
            cancelled.CancelledAt)));
    }
}
