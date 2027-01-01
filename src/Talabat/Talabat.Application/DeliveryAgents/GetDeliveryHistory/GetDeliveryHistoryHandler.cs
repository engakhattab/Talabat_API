using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.DeliveryAgents.GetDeliveryHistory;

public sealed class GetDeliveryHistoryHandler
{
    private readonly IDeliveryRepository _deliveryRepository;
    private readonly IOrderFulfillmentRepository _fulfillmentRepository;

    public GetDeliveryHistoryHandler(
        IDeliveryRepository deliveryRepository,
        IOrderFulfillmentRepository fulfillmentRepository)
    {
        _deliveryRepository = deliveryRepository ?? throw new ArgumentNullException(nameof(deliveryRepository));
        _fulfillmentRepository = fulfillmentRepository ?? throw new ArgumentNullException(nameof(fulfillmentRepository));
    }

    public async Task<UseCaseResult<IReadOnlyCollection<DeliveryHistoryDto>>> Handle(
        GetDeliveryHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var agentId = query.AgentId;

        var deliveries = await _deliveryRepository.GetAssignedToAgentAsync(agentId, cancellationToken);

        // A cancelled delivery shows why the order was cancelled (design D7, Q20); the code lives on the fulfillment.
        var cancelledOrderIds = deliveries
            .Where(d => d.Status == DeliveryStatus.Cancelled)
            .Select(d => d.OrderId)
            .ToList();
        var reasonCodes = cancelledOrderIds.Count == 0
            ? []
            : (await _fulfillmentRepository.GetByOrderIdsAsync(cancelledOrderIds, cancellationToken))
                .Where(f => f.Status == OrderFulfillmentStatus.Cancelled)
                .ToDictionary(f => f.OrderId, f => f.ReasonCode);

        var dtos = deliveries
            .Select(d => new DeliveryHistoryDto(
                d.Id,
                d.OrderId,
                d.RestaurantId,
                d.Status,
                d.DeliveryAddress.Street,
                d.DeliveryAddress.City,
                d.DeliveryAddress.BuildingNumber,
                d.DeliveryAddress.Floor,
                d.AssignedAt,
                d.DeliveredAt,
                // A failed delivery shows the reason reported for it (BR-DEL-018), by the agent or by an Admin for them; it
                // lives on the delivery.
                d.Status == DeliveryStatus.Failed
                    ? d.FailureReasonCode
                    : reasonCodes.GetValueOrDefault(d.OrderId)))
            .ToList()
            .AsReadOnly();

        return UseCaseResult<IReadOnlyCollection<DeliveryHistoryDto>>.Success(dtos);
    }
}
