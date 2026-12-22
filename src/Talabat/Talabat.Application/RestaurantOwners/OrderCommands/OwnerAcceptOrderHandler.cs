using Talabat.Application.Common.Results;
using Talabat.Application.Fulfillment.AcceptOrder;

namespace Talabat.Application.RestaurantOwners.OrderCommands;

/// <summary>The owner accepts an order of their restaurant (user story 23) through the Admin's acceptance use case, as the restaurant: the delivery is created in the same transaction (BR-DEL-016).</summary>
public sealed class OwnerAcceptOrderHandler
{
    private readonly OwnedOrderScope _scope;
    private readonly AcceptOrderHandler _handler;

    public OwnerAcceptOrderHandler(OwnedOrderScope scope, AcceptOrderHandler handler)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Task<UseCaseResult<AcceptedOrder>> Handle(OwnerAcceptOrderCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.RunAsRestaurantAsync(
            command.OwnerId,
            command.OrderId,
            restaurant => _handler.Handle(new AcceptOrderCommand(command.OrderId, restaurant), cancellationToken),
            cancellationToken);
    }
}
