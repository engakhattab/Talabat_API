using Talabat.Application.Common.Results;
using Talabat.Application.Fulfillment.CancelOrder;

namespace Talabat.Application.RestaurantOwners.OrderCommands;

/// <summary>The owner cancels an accepted order before the Hand-over with a restaurant-cancel reason code (user story 27, design D7, D13). The recorded actor is the restaurant; the delivery is cancelled and a claimed agent freed in the same transaction.</summary>
public sealed class OwnerCancelOrderHandler
{
    private readonly OwnedOrderScope _scope;
    private readonly CancelFulfillmentHandler _handler;

    public OwnerCancelOrderHandler(OwnedOrderScope scope, CancelFulfillmentHandler handler)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Task<UseCaseResult<CancelledFulfillment>> Handle(OwnerCancelOrderCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.RunAsRestaurantAsync(
            command.OwnerId,
            command.OrderId,
            restaurant => _handler.Handle(new CancelFulfillmentCommand(command.OrderId, restaurant, command.ReasonCode, command.Note), cancellationToken),
            cancellationToken);
    }
}
