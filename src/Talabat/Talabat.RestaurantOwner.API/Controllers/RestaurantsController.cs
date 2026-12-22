using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.Abstractions;
using Talabat.Application.RestaurantOwners.GetMyRestaurant;
using Talabat.Application.RestaurantOwners.GetMyRestaurants;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.RestaurantOwner.API.Auth;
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

    public RestaurantsController(
        ICurrentUser currentUser,
        GetMyRestaurantsHandler getMyRestaurants,
        GetMyRestaurantHandler getMyRestaurant)
    {
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _getMyRestaurants = getMyRestaurants ?? throw new ArgumentNullException(nameof(getMyRestaurants));
        _getMyRestaurant = getMyRestaurant ?? throw new ArgumentNullException(nameof(getMyRestaurant));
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
