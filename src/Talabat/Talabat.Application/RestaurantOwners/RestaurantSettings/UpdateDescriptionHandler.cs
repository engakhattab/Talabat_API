using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.RestaurantSettings;

/// <summary>The owner edits the restaurant's description (user story 42); name and pickup address stay with the Admin.</summary>
public sealed class UpdateDescriptionHandler
{
    private readonly OwnedRestaurantScope _scope;

    public UpdateDescriptionHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<OwnedRestaurantDetails>> Handle(
        UpdateDescriptionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.UpdateAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant => restaurant.UpdateDescription(command.Description),
            cancellationToken);
    }
}
