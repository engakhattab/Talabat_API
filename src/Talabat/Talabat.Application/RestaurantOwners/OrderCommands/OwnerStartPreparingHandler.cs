using Talabat.Application.Common.Results;
using Talabat.Application.Fulfillment.StartPreparing;

namespace Talabat.Application.RestaurantOwners.OrderCommands;

/// <summary>The owner starts preparing an accepted order of their restaurant (user story 25).</summary>
public sealed class OwnerStartPreparingHandler
{
    private readonly OwnedOrderScope _scope;
    private readonly StartPreparingHandler _handler;

    public OwnerStartPreparingHandler(OwnedOrderScope scope, StartPreparingHandler handler)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Task<UseCaseResult<PreparingOrder>> Handle(OwnerStartPreparingCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.RunAsRestaurantAsync(
            command.OwnerId,
            command.OrderId,
            restaurant => _handler.Handle(new StartPreparingCommand(command.OrderId, restaurant), cancellationToken),
            cancellationToken);
    }
}
