using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Application.RestaurantOwners.RestaurantSettings;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.RestaurantOwners.CatalogCommands;

/// <summary>
/// The owner adds a product, available at once (user stories 45-46, 50). A name already used by a product that is not
/// Removed is a 409 DuplicateProduct. It has no image: editing images is out of scope.
/// </summary>
public sealed class AddProductHandler
{
    private readonly OwnedRestaurantScope _scope;

    public AddProductHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<OwnedProduct>> Handle(
        AddProductCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.UpdateProductAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant => restaurant.AddProduct(
                command.Name, command.Description, new Money(command.Price), imageUrl: null),
            cancellationToken);
    }
}
