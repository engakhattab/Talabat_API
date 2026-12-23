using Microsoft.AspNetCore.Mvc;
using Talabat.Application.Catalog.BrowseRestaurants;
using Talabat.Application.Catalog.GetRestaurantMenu;
using Talabat.Application.Common.Results;
using Talabat.Api.Shared.Extensions;
using Talabat.Customer.API.Contracts.Catalog;
using Talabat.Customer.API.Extensions;

namespace Talabat.Customer.API.Controllers;

[ApiController]
[Route("api/catalog")]
[Tags("Catalog")]
[Produces("application/json")]
public sealed class CatalogController : ControllerBase
{
    private readonly BrowseRestaurantsHandler _browseRestaurantsHandler;
    private readonly GetRestaurantMenuHandler _getRestaurantMenuHandler;
    private readonly CatalogImageUrls _imageUrls;

    public CatalogController(
        BrowseRestaurantsHandler browseRestaurantsHandler,
        GetRestaurantMenuHandler getRestaurantMenuHandler,
        CatalogImageUrls imageUrls)
    {
        _imageUrls = imageUrls;
        _browseRestaurantsHandler = browseRestaurantsHandler;
        _getRestaurantMenuHandler = getRestaurantMenuHandler;
    }

    [HttpGet("restaurants", Name = "GetRestaurants")]
    [ProducesResponseType<RestaurantListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRestaurants(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await _browseRestaurantsHandler.Handle(
            new BrowseRestaurantsQuery(page, pageSize),
            cancellationToken);

        return result.ToActionResult(restaurants =>
        {
            var items = restaurants.Items.Select(r => new RestaurantSummaryDto(
                r.Id, r.Name, r.Description, _imageUrls.ToAbsolute(r.ImageUrl), r.IsOpen,
                r.OpensAt, r.ClosesAt, r.OpenState)).ToList();

            return Ok(new RestaurantListResponse(
                items, restaurants.Page, restaurants.PageSize, restaurants.TotalCount));
        });
    }

    [HttpGet("restaurants/{restaurantId:int}/menu", Name = "GetRestaurantMenu")]
    [ProducesResponseType<MenuResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMenu(
        int restaurantId,
        CancellationToken cancellationToken)
    {
        var result = await _getRestaurantMenuHandler.Handle(
            new GetRestaurantMenuQuery(restaurantId),
            cancellationToken);

        return result.ToActionResult(menu =>
        {
            var products = menu.Products.Select(p => new MenuProductDto(
                p.Id, p.Name, p.Description, _imageUrls.ToAbsolute(p.ImageUrl),
                new Contracts.Common.MoneyDto(p.CurrentPrice.Amount),
                p.IsAvailable)).ToList();

            return Ok(new MenuResponse(
                menu.RestaurantId,
                menu.RestaurantName,
                products,
                menu.Description,
                _imageUrls.ToAbsolute(menu.ImageUrl),
                menu.IsOpen,
                menu.OpensAt,
                menu.ClosesAt,
                menu.OpenState));
        });
    }
}
