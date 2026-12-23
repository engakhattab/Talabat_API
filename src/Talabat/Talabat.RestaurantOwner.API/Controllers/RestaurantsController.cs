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
using Talabat.Application.RestaurantOwners.RestaurantSettings;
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
    private readonly PauseRestaurantHandler _pause;
    private readonly ResumeRestaurantHandler _resume;
    private readonly UpdateOpeningHoursHandler _updateOpeningHours;
    private readonly UpdateDescriptionHandler _updateDescription;

    public RestaurantsController(
        ICurrentUser currentUser,
        GetMyRestaurantsHandler getMyRestaurants,
        GetMyRestaurantHandler getMyRestaurant,
        GetActiveOrdersHandler getActiveOrders,
        GetRestaurantOrderHistoryHandler getOrderHistory,
        PauseRestaurantHandler pause,
        ResumeRestaurantHandler resume,
        UpdateOpeningHoursHandler updateOpeningHours,
        UpdateDescriptionHandler updateDescription)
    {
        _pause = pause ?? throw new ArgumentNullException(nameof(pause));
        _resume = resume ?? throw new ArgumentNullException(nameof(resume));
        _updateOpeningHours = updateOpeningHours ?? throw new ArgumentNullException(nameof(updateOpeningHours));
        _updateDescription = updateDescription ?? throw new ArgumentNullException(nameof(updateDescription));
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

    /// <summary>
    /// Stops taking new orders: customers see the restaurant as not open and cannot check out from it. Orders already
    /// placed are untouched. Pausing a paused restaurant is fine. Returns the restaurant as it now is.
    /// </summary>
    [HttpPost("{restaurantId:int}/pause", Name = "PauseRestaurant")]
    [ProducesResponseType<OwnedRestaurantDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Pause(int restaurantId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _pause.Handle(new PauseRestaurantCommand(ownerId, restaurantId), cancellationToken);
        return result.ToActionResult(restaurant => Ok(ToResponse(restaurant)));
    }

    /// <summary>Takes new orders again. Resuming a restaurant that is not paused is fine. Returns the restaurant as it now is.</summary>
    [HttpPost("{restaurantId:int}/resume", Name = "ResumeRestaurant")]
    [ProducesResponseType<OwnedRestaurantDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Resume(int restaurantId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _resume.Handle(new ResumeRestaurantCommand(ownerId, restaurantId), cancellationToken);
        return result.ToActionResult(restaurant => Ok(ToResponse(restaurant)));
    }

    /// <summary>
    /// Replaces the single daily opening range (Cairo time; may cross midnight). Equal or missing times: 400
    /// InvalidOpeningHours. Returns the restaurant as it now is.
    /// </summary>
    [HttpPut("{restaurantId:int}/opening-hours", Name = "UpdateOpeningHours")]
    [ProducesResponseType<OwnedRestaurantDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateOpeningHours(
        int restaurantId,
        UpdateOpeningHoursRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _updateOpeningHours.Handle(
            new UpdateOpeningHoursCommand(ownerId, restaurantId, request.OpensAt, request.ClosesAt),
            cancellationToken);
        return result.ToActionResult(restaurant => Ok(ToResponse(restaurant)));
    }

    /// <summary>
    /// Replaces the description. The name and pickup address stay with the platform. Returns the restaurant as it now is.
    /// </summary>
    [HttpPut("{restaurantId:int}/description", Name = "UpdateDescription")]
    [ProducesResponseType<OwnedRestaurantDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateDescription(
        int restaurantId,
        UpdateDescriptionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _updateDescription.Handle(
            new UpdateDescriptionCommand(ownerId, restaurantId, request.Description),
            cancellationToken);
        return result.ToActionResult(restaurant => Ok(ToResponse(restaurant)));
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
