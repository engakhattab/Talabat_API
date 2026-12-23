using Talabat.Application.Common.Results;
using Talabat.Application.Ordering.Mapping;
using Talabat.Application.Ordering.Models;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.Ordering.GetOrderDetails;

public sealed class GetOrderDetailsHandler
{
    private readonly IOrderRepository _orderRepository;
    private readonly IOrderFulfillmentRepository _fulfillmentRepository;
    private readonly IDeliveryRepository _deliveryRepository;
    private readonly IUserRepository _userRepository;

    public GetOrderDetailsHandler(
        IOrderRepository orderRepository,
        IOrderFulfillmentRepository fulfillmentRepository,
        IDeliveryRepository deliveryRepository,
        IUserRepository userRepository)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _orderRepository = orderRepository ?? throw new ArgumentNullException(nameof(orderRepository));
        _fulfillmentRepository = fulfillmentRepository ?? throw new ArgumentNullException(nameof(fulfillmentRepository));
        _deliveryRepository = deliveryRepository ?? throw new ArgumentNullException(nameof(deliveryRepository));
    }

    public async Task<UseCaseResult<OrderDetails>> Handle(
        GetOrderDetailsQuery query,
        CancellationToken cancellationToken = default)
    {
        var order = await _orderRepository.GetByIdForCustomerAsync(
            query.OrderId,
            query.CustomerId,
            cancellationToken);

        if (order is null)
        {
            return UseCaseResult<OrderDetails>.Failure(
                DomainExceptionMapper.NotFound(
                    ApplicationErrorCodes.OrderNotFound,
                    "Order was not found."));
        }

        var fulfillment = await _fulfillmentRepository.GetByOrderIdAsync(order.Id, cancellationToken)
            ?? throw new InvalidOperationException($"Order {order.Id} has no order fulfillment.");
        var delivery = await _deliveryRepository.GetByOrderIdAsync(order.Id, cancellationToken);
        var progress = CustomerOrderStatusMapper.Map(fulfillment, delivery);
        var timeline = OrderTimelineMapper.Map(fulfillment, delivery);
        var agentFirstName = await GetAgentFirstNameAsync(progress, delivery, cancellationToken);

        return UseCaseResult<OrderDetails>.Success(
            OrderMapper.ToDetails(order, progress, timeline, agentFirstName));
    }

    // The name follows what the customer is told: only when the progress says an agent is assigned, so the two fields
    // never disagree. A Release clears AssignedAgentId; a cancel after a claim keeps it for the agent's history
    // (Delivery.CancelAssigned), but the customer then sees no agent, so no name either. After Delivered or
    // DeliveryFailed the agent stays named.
    private async Task<string?> GetAgentFirstNameAsync(
        CustomerOrderProgress progress,
        Delivery? delivery,
        CancellationToken cancellationToken)
    {
        if (!progress.DeliveryAgentAssigned || delivery?.AssignedAgentId is not { } agentId)
        {
            return null;
        }

        var agent = await _userRepository.GetByIdReadOnlyAsync(agentId, cancellationToken);
        return agent is null ? null : OrderMapper.FirstNameOf(agent.FullName);
    }
}
