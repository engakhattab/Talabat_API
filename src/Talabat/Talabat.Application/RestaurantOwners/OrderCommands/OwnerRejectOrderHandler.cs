using Talabat.Application.Common.Results;
using Talabat.Application.Fulfillment.RejectOrder;

namespace Talabat.Application.RestaurantOwners.OrderCommands;

/// <summary>The owner rejects an order awaiting their decision with a rejection reason code (user story 24, design D13).</summary>
public sealed class OwnerRejectOrderHandler
{
    private readonly OwnedOrderScope _scope;
    private readonly RejectOrderHandler _handler;

    public OwnerRejectOrderHandler(OwnedOrderScope scope, RejectOrderHandler handler)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Task<UseCaseResult<RejectedOrder>> Handle(OwnerRejectOrderCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _scope.RunAsRestaurantAsync(
            command.OwnerId,
            command.OrderId,
            restaurant => _handler.Handle(new RejectOrderCommand(command.OrderId, restaurant, command.ReasonCode, command.Note), cancellationToken),
            cancellationToken);
    }
}
