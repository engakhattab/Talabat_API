using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.RestaurantOwner.API.Contracts.Orders;

/// <summary>Read model → HTTP contract, so the contract can evolve apart from the Application models.</summary>
internal static class OwnerOrderMapping
{
    public static OwnerActiveOrderResponse ToActiveResponse(this OwnerOrder order) =>
        new(
            order.Id,
            order.RestaurantId,
            order.PlacedAt,
            order.AcceptanceDeadline,
            order.Lines.Select(ToResponse).ToList(),
            order.Total,
            order.FulfillmentStatus,
            order.CustomerFirstName,
            order.DeliveryStatus,
            order.DeliveryAgentFirstName);

    public static OwnerOrderResponse ToResponse(this OwnerOrder order) =>
        new(
            order.Id,
            order.RestaurantId,
            order.PlacedAt,
            order.Lines.Select(ToResponse).ToList(),
            order.Total,
            order.FulfillmentStatus,
            order.CustomerFirstName,
            order.DeliveryStatus,
            order.DeliveryAgentFirstName,
            order.CancelledBy,
            order.ReasonCode,
            order.ReasonNote);

    private static OwnerOrderLineResponse ToResponse(OwnerOrderLine line) =>
        new(line.ProductId, line.Name, line.Quantity, line.UnitPrice, line.LineTotal);
}
