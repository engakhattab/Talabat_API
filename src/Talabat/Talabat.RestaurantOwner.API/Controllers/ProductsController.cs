using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Talabat.Api.Shared.Extensions;
using Talabat.Application.Abstractions;
using Talabat.Application.RestaurantOwners.CatalogCommands;
using Talabat.Application.RestaurantOwners.GetOwnedProducts;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.RestaurantOwner.API.Auth;
using Talabat.RestaurantOwner.API.Contracts.Products;

namespace Talabat.RestaurantOwner.API.Controllers;

/// <summary>
/// The catalog of one of the caller's restaurants. A restaurant that is not theirs is a 404 RestaurantNotFound; a
/// product that is missing, Removed or of another restaurant is a 404 ProductNotFound.
/// </summary>
[ApiController]
[Route("api/owner/restaurants/{restaurantId:int}/products")]
[Tags("Products")]
[Authorize(Policy = AuthorizationPolicies.RestaurantOwnerAccess)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class ProductsController : ControllerBase
{
    private readonly ICurrentUser _currentUser;
    private readonly GetOwnedProductsHandler _getProducts;
    private readonly AddProductHandler _addProduct;
    private readonly UpdateProductHandler _updateProduct;
    private readonly SetProductAvailabilityHandler _setAvailability;
    private readonly RemoveProductHandler _removeProduct;

    public ProductsController(
        ICurrentUser currentUser,
        GetOwnedProductsHandler getProducts,
        AddProductHandler addProduct,
        UpdateProductHandler updateProduct,
        SetProductAvailabilityHandler setAvailability,
        RemoveProductHandler removeProduct)
    {
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _getProducts = getProducts ?? throw new ArgumentNullException(nameof(getProducts));
        _addProduct = addProduct ?? throw new ArgumentNullException(nameof(addProduct));
        _updateProduct = updateProduct ?? throw new ArgumentNullException(nameof(updateProduct));
        _setAvailability = setAvailability ?? throw new ArgumentNullException(nameof(setAvailability));
        _removeProduct = removeProduct ?? throw new ArgumentNullException(nameof(removeProduct));
    }

    /// <summary>The whole catalog by name, unavailable products included; not paged.</summary>
    [HttpGet(Name = "GetProducts")]
    [ProducesResponseType<IReadOnlyList<ProductResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProducts(int restaurantId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _getProducts.Handle(new GetOwnedProductsQuery(ownerId, restaurantId), cancellationToken);
        return result.ToActionResult(products => Ok(products.Select(ToResponse).ToList()));
    }

    /// <summary>Adds a product, available at once. A name already on the menu (ignoring case) is a 409 DuplicateProduct.</summary>
    [HttpPost(Name = "AddProduct")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddProduct(
        int restaurantId,
        ProductRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _addProduct.Handle(
            new AddProductCommand(ownerId, restaurantId, request.Name, request.Description, request.Price),
            cancellationToken);
        return result.ToActionResult(product =>
            Created($"/api/owner/restaurants/{restaurantId}/products", ToResponse(product)));
    }

    /// <summary>
    /// Edits name, description and price; availability is kept. The new price applies at the next checkout. A name used
    /// by another product (ignoring case) is a 409 DuplicateProduct.
    /// </summary>
    [HttpPut("{productId:int}", Name = "UpdateProduct")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateProduct(
        int restaurantId,
        int productId,
        ProductRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _updateProduct.Handle(
            new UpdateProductCommand(
                ownerId, restaurantId, productId, request.Name, request.Description, request.Price),
            cancellationToken);
        return result.ToActionResult(product => Ok(ToResponse(product)));
    }

    /// <summary>Customers can order the product again. Repeating it is fine.</summary>
    [HttpPost("{productId:int}/mark-available", Name = "MarkProductAvailable")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> MarkAvailable(int restaurantId, int productId, CancellationToken cancellationToken) =>
        SetAvailabilityAsync(restaurantId, productId, isAvailable: true, cancellationToken);

    /// <summary>Customers still see the product but cannot order it. Repeating it is fine.</summary>
    [HttpPost("{productId:int}/mark-unavailable", Name = "MarkProductUnavailable")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> MarkUnavailable(int restaurantId, int productId, CancellationToken cancellationToken) =>
        SetAvailabilityAsync(restaurantId, productId, isAvailable: false, cancellationToken);

    /// <summary>Removes the product for good: it leaves the catalog and the menu, and its name is free again.</summary>
    [HttpDelete("{productId:int}", Name = "RemoveProduct")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveProduct(int restaurantId, int productId, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _removeProduct.Handle(
            new RemoveProductCommand(ownerId, restaurantId, productId), cancellationToken);
        return result.ToActionResult(_ => NoContent());
    }

    private async Task<IActionResult> SetAvailabilityAsync(
        int restaurantId, int productId, bool isAvailable, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            return Forbid();
        }

        var result = await _setAvailability.Handle(
            new SetProductAvailabilityCommand(ownerId, restaurantId, productId, isAvailable), cancellationToken);
        return result.ToActionResult(product => Ok(ToResponse(product)));
    }

    private static ProductResponse ToResponse(OwnedProduct product) =>
        new(product.Id, product.Name, product.Description, product.Price, product.IsAvailable, product.ImageUrl);
}
