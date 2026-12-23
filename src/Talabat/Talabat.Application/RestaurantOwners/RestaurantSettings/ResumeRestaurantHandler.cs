using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.RestaurantSettings;

/// <summary>The owner takes new orders again (user story 34). Idempotent.</summary>
public sealed class ResumeRestaurantHandler
{
    private readonly OwnedRestaurantScope _scope;

    public ResumeRestaurantHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<OwnedRestaurantDetails>> Handle(
        ResumeRestaurantCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.UpdateAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant => restaurant.Resume(),
            cancellationToken);
    }
}
