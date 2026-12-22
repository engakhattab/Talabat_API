using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.Abstractions;
using Talabat.Application.RestaurantOwners.GetOwnedOrder;
using Talabat.RestaurantOwner.API.Auth;
using Talabat.RestaurantOwner.API.Contracts.Orders;

namespace Talabat.RestaurantOwner.API.Controllers;

/// <summary>
/// Order-scoped owner routes, mirroring the Admin host's <c>/api/orders/{orderId}</c>. The order must belong to one of
/// the caller's restaurants; otherwise it does not exist for them (404).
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

    public OrdersController(ICurrentUser currentUser, GetOwnedOrderHandler getOwnedOrder)
    {
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _getOwnedOrder = getOwnedOrder ?? throw new ArgumentNullException(nameof(getOwnedOrder));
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
}
