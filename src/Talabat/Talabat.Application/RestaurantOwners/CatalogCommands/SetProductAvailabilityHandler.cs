using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Application.RestaurantOwners.RestaurantSettings;

namespace Talabat.Application.RestaurantOwners.CatalogCommands;

/// <summary>The owner marks a product unavailable or available again (user story 48). Repeating it is fine.</summary>
public sealed class SetProductAvailabilityHandler
{
    private readonly OwnedRestaurantScope _scope;

    public SetProductAvailabilityHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<OwnedProduct>> Handle(
        SetProductAvailabilityCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.UpdateProductAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant =>
            {
                if (command.IsAvailable)
                {
                    restaurant.MarkProductAvailable(command.ProductId);
                }
                else
                {
                    restaurant.MarkProductUnavailable(command.ProductId);
                }

                return restaurant.FindProduct(command.ProductId)!;
            },
            cancellationToken);
    }
}
