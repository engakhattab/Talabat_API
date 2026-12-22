using Talabat.Application.Common.Results;
using Talabat.Application.Fulfillment.MarkReady;

namespace Talabat.Application.RestaurantOwners.OrderCommands;

/// <summary>The owner marks a preparing order of their restaurant ready for pickup (user story 26).</summary>
public sealed class OwnerMarkReadyHandler
{
    private readonly OwnedOrderScope _scope;
    private readonly MarkReadyHandler _handler;

    public OwnerMarkReadyHandler(OwnedOrderScope scope, MarkReadyHandler handler)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Task<UseCaseResult<ReadyOrder>> Handle(OwnerMarkReadyCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.RunAsRestaurantAsync(
            command.OwnerId,
            command.OrderId,
            restaurant => _handler.Handle(new MarkReadyCommand(command.OrderId, restaurant), cancellationToken),
            cancellationToken);
    }
}
