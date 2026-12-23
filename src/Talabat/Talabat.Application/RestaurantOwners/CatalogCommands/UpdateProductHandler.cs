using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Application.RestaurantOwners.RestaurantSettings;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.RestaurantOwners.CatalogCommands;

/// <summary>The owner edits name, description and price (user story 47); availability and image are kept.</summary>
public sealed class UpdateProductHandler
{
    private readonly OwnedRestaurantScope _scope;

    public UpdateProductHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<OwnedProduct>> Handle(
        UpdateProductCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.UpdateProductAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant =>
            {
                restaurant.UpdateProduct(
                    command.ProductId, command.Name, command.Description, new Money(command.Price));
                return restaurant.FindProduct(command.ProductId)!;
            },
            cancellationToken);
    }
}
