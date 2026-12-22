using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.Abstractions;
using Talabat.Application.Common.Paging;
using Talabat.Application.RestaurantOwners.GetActiveOrders;
using Talabat.Application.RestaurantOwners.GetRestaurantOrderHistory;
using Talabat.Application.RestaurantOwners.GetMyRestaurant;
using Talabat.Application.RestaurantOwners.GetMyRestaurants;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.RestaurantOwner.API.Auth;
using Talabat.RestaurantOwner.API.Contracts.Orders;
using Talabat.RestaurantOwner.API.Contracts.Restaurants;

namespace Talabat.RestaurantOwner.API.Controllers;

/// <summary>The caller's restaurants. The owner is always the token's subject; no route takes a user id.</summary>
[ApiController]
[Route("api/owner/restaurants")]
[Tags("Restaurants")]
[Authorize(Policy = AuthorizationPolicies.RestaurantOwnerAccess)]
[Produces("application/json")]
public sealed class RestaurantsController : ControllerBase
{
    private readonly ICurrentUser _currentUser;
    private readonly GetMyRestaurantsHandler _getMyRestaurants;
    private readonly GetMyRestaurantHandler _getMyRestaurant;
    private readonly GetActiveOrdersHandler _getActiveOrders;
    private readonly GetRestaurantOrderHistoryHandler _getOrderHistory;

    public RestaurantsController(
        ICurrentUser currentUser,
        GetMyRestaurantsHandler getMyRestaurants,
        GetMyRestaurantHandler getMyRestaurant,
        GetActiveOrdersHandler getActiveOrders,
        GetRestaurantOrderHistoryHandler getOrderHistory)
    {
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _getMyRestaurants = getMyRestaurants ?? throw new ArgumentNullException(nameof(getMyRestaurants));
        _getMyRestaurant = getMyRestaurant ?? throw new ArgumentNullException(nameof(getMyRestaurant));
        _getActiveOrders = getActiveOrders ?? throw new ArgumentNullException(nameof(getActiveOrders));
        _getOrderHistory = getOrderHistory ?? throw new ArgumentNullException(nameof(getOrderHistory));
    }

    [HttpGet(Name = "GetMyRestaurants")]
    [ProducesResponseType<IReadOnlyList<OwnedRestaurantResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyRestaurants(CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _getMyRestaurants.Handle(new GetMyRestaurantsQuery(ownerId), cancellationToken);
        return result.ToActionResult(restaurants => Ok(restaurants.Select(ToResponse).ToList()));
    }

    [HttpGet("{restaurantId:int}", Name = "GetMyRestaurant")]
    [ProducesResponseType<OwnedRestaurantDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyRestaurant(int restaurantId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _getMyRestaurant.Handle(new GetMyRestaurantQuery(ownerId, restaurantId), cancellationToken);
        return result.ToActionResult(restaurant => Ok(ToResponse(restaurant)));
    }

    [HttpGet("{restaurantId:int}/orders/active", Name = "GetActiveOrders")]
    [ProducesResponseType<IReadOnlyList<OwnerActiveOrderResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetActiveOrders(int restaurantId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _getActiveOrders.Handle(new GetActiveOrdersQuery(ownerId, restaurantId), cancellationToken);
        return result.ToActionResult(orders => Ok(orders.Select(order => order.ToActiveResponse()).ToList()));
    }

    [HttpGet("{restaurantId:int}/orders/history", Name = "GetOrderHistory")]
    [ProducesResponseType<OwnerOrderHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrderHistory(
        int restaurantId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PageRequest.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _getOrderHistory.Handle(
            new GetRestaurantOrderHistoryQuery(ownerId, restaurantId, page, pageSize),
            cancellationToken);
        return result.ToActionResult(history => Ok(new OwnerOrderHistoryResponse(
            history.Items.Select(order => order.ToResponse()).ToList(),
            history.Page,
            history.PageSize,
            history.TotalCount)));
    }

    private static OwnedRestaurantResponse ToResponse(OwnedRestaurantSummary restaurant) =>
        new(
            restaurant.Id,
            restaurant.Name,
            restaurant.IsListed,
            restaurant.IsPaused,
            restaurant.IsOpen,
            new OpeningHoursResponse(restaurant.OpeningHours.OpensAt, restaurant.OpeningHours.ClosesAt));

    private static OwnedRestaurantDetailsResponse ToResponse(OwnedRestaurantDetails restaurant) =>
        new(
            restaurant.Id,
            restaurant.Name,
            restaurant.Description,
            restaurant.IsListed,
            restaurant.IsPaused,
            restaurant.IsOpen,
            new OpeningHoursResponse(restaurant.OpeningHours.OpensAt, restaurant.OpeningHours.ClosesAt),
            new PickupAddressResponse(
                restaurant.PickupAddress.Street,
                restaurant.PickupAddress.City,
                restaurant.PickupAddress.BuildingNumber,
                restaurant.PickupAddress.Floor));
}
