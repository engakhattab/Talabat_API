using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.RestaurantSettings;

/// <summary>
/// The owner stops taking new orders (user story 33). Idempotent; orders already placed keep going (user story 35), and
/// customers see the restaurant as not open and cannot check out from it (Q13).
/// </summary>
public sealed class PauseRestaurantHandler
{
    private readonly OwnedRestaurantScope _scope;

    public PauseRestaurantHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<OwnedRestaurantDetails>> Handle(
        PauseRestaurantCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.UpdateAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant => restaurant.Pause(),
            cancellationToken);
    }
}
