using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.RestaurantSettings;

namespace Talabat.Application.RestaurantOwners.CatalogCommands;

/// <summary>
/// The owner removes a product for good (user stories 49-51). The result is the removed product's id: there is nothing
/// left to show. Removing it again is a 404, like any other action on it.
/// </summary>
public sealed class RemoveProductHandler
{
    private readonly OwnedRestaurantScope _scope;

    public RemoveProductHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<int>> Handle(
        RemoveProductCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.ChangeAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant =>
            {
                restaurant.RemoveProduct(command.ProductId);
                return command.ProductId;
            },
            cancellationToken);
    }
}
