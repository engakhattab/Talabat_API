using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.RestaurantSettings;

/// <summary>
/// The owner replaces the single daily Opening Hours (user stories 37–38, Q15). The range may cross midnight; a missing
/// time or a start equal to the end is refused (400 InvalidOpeningHours) and the current hours are kept.
/// </summary>
public sealed class UpdateOpeningHoursHandler
{
    private readonly OwnedRestaurantScope _scope;

    public UpdateOpeningHoursHandler(OwnedRestaurantScope scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    public Task<UseCaseResult<OwnedRestaurantDetails>> Handle(
        UpdateOpeningHoursCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.OpensAt is not { } opensAt || command.ClosesAt is not { } closesAt)
        {
            return Task.FromResult(UseCaseResult<OwnedRestaurantDetails>.Failure(DomainExceptionMapper.Validation(
                ApplicationErrorCodes.InvalidOpeningHours,
                "Opening hours need both opensAt and closesAt.")));
        }

        return _scope.UpdateAsync(
            command.OwnerId,
            command.RestaurantId,
            restaurant => restaurant.UpdateOpeningHours(opensAt, closesAt),
            cancellationToken);
    }
}
