using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.DeliveryAgents.GetPendingDeliveries;

public sealed class GetPendingDeliveriesHandler
{
    private readonly IDeliveryRepository _deliveryRepository;
    private readonly IOrderFulfillmentRepository _fulfillmentRepository;
    private readonly IOrderRepository _orderRepository;

    public GetPendingDeliveriesHandler(
        IDeliveryRepository deliveryRepository,
        IOrderFulfillmentRepository fulfillmentRepository,
        IOrderRepository orderRepository)
    {
        _orderRepository = orderRepository ?? throw new ArgumentNullException(nameof(orderRepository));
        _deliveryRepository = deliveryRepository ?? throw new ArgumentNullException(nameof(deliveryRepository));
        _fulfillmentRepository = fulfillmentRepository ?? throw new ArgumentNullException(nameof(fulfillmentRepository));
    }

    public async Task<UseCaseResult<IReadOnlyCollection<PendingDeliveryDto>>> Handle(
        GetPendingDeliveriesQuery query,
        CancellationToken cancellationToken = default)
    {
        var deliveries = await _deliveryRepository.GetPendingAssignmentAsync(cancellationToken);

        // Delivery agents see the order fulfillment status before they claim (D5); one read for the whole page.
        var fulfillments = await _fulfillmentRepository.GetByOrderIdsAsync(
            deliveries.Select(d => d.OrderId).ToList(),
            cancellationToken);
        IReadOnlyDictionary<int, OrderFulfillmentStatus> fulfillmentStatusByOrder =
            fulfillments.ToDictionary(f => f.OrderId, f => f.Status);

        // The cash to collect and the number of dishes, so an agent knows what they take on before a Claim (Phase 6b B2).
        // No customer name, address or phone: those appear only once the agent holds the delivery.
        var summaryByOrder = await _orderRepository.GetSummariesByOrderAsync(deliveries, cancellationToken);

        var dtos = deliveries
            .Select(d =>
            {
                var fulfillmentStatus = fulfillmentStatusByOrder.RequiredStatusFor(d);
                var order = summaryByOrder.RequiredSummaryFor(d);
                return new PendingDeliveryDto(
                    d.Id,
                    d.OrderId,
                    d.RestaurantId,
                    d.Status,
                    d.RestaurantName,
                    d.RestaurantPickupAddress.Street,
                    d.RestaurantPickupAddress.City,
                    d.CreatedAt,
                    fulfillmentStatus,
                    order.Total,
                    order.DishCount);
            })
            .ToList()
            .AsReadOnly();

        return UseCaseResult<IReadOnlyCollection<PendingDeliveryDto>>.Success(dtos);
    }
}
