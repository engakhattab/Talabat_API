using Talabat.Admin.API.Contracts.RecordEntries;
using Talabat.Application.AdminOrders;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>
/// One order: what was ordered, who it is between, the timelines of its fulfillment and its delivery, why it ended
/// early and its entries of the Record, newest first. <c>agent</c> and <c>delivery</c> are null while there is none, and
/// <c>resolution</c> until a delivery failure is settled.
/// </summary>
public sealed record OrderDetailsResponse(
    int Id,
    DateTime PlacedAt,
    CustomerOrderStatus Status,
    decimal Total,
    IReadOnlyList<OrderLineResponse> Lines,
    OrderPersonResponse Customer,
    OrderRestaurantResponse Restaurant,
    OrderPersonResponse? Agent,
    OrderAddressResponse DeliveryAddress,
    OrderFulfillmentResponse Fulfillment,
    OrderDeliveryResponse? Delivery,
    CancellationActor? CancelledBy,
    FulfillmentReasonCode? ReasonCode,
    string? ReasonNote,
    OrderResolutionResponse? Resolution,
    IReadOnlyList<RecordEntryResponse> RecordEntries)
{
    public static OrderDetailsResponse From(AdminOrderWithRecord found)
    {
        var order = found.Order;

        return new OrderDetailsResponse(
            order.Id,
            order.PlacedAt,
            order.Status,
            order.Total,
            order.Lines.Select(OrderLineResponse.From).ToList(),
            OrderPersonResponse.From(order.Customer),
            OrderRestaurantResponse.From(order.Restaurant),
            order.Agent is null ? null : OrderPersonResponse.From(order.Agent),
            OrderAddressResponse.From(order.DeliveryAddress),
            OrderFulfillmentResponse.From(order.Fulfillment),
            order.Delivery is null ? null : OrderDeliveryResponse.From(order.Delivery),
            order.CancelledBy,
            order.ReasonCode,
            order.ReasonNote,
            order.Resolution is null ? null : OrderResolutionResponse.From(order.Resolution),
            found.RecordEntries.Select(RecordEntryResponse.From).ToList());
    }
}

public sealed record OrderResolutionResponse(ResolutionOutcome Outcome, string? Note, DateTime ResolvedAt)
{
    public static OrderResolutionResponse From(AdminOrderResolution resolution) =>
        new(resolution.Outcome, resolution.Note, resolution.ResolvedAt);
}

public sealed record OrderLineResponse(int ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal)
{
    public static OrderLineResponse From(AdminOrderLine line) =>
        new(line.ProductId, line.Name, line.Quantity, line.UnitPrice, line.LineTotal);
}

public sealed record OrderPersonResponse(int Id, string FullName, string? PhoneNumber, string? Email)
{
    public static OrderPersonResponse From(AdminOrderPerson person) =>
        new(person.Id, person.FullName, person.PhoneNumber, person.Email);
}

/// <summary><c>kitchenPhoneNumber</c> is the current owner's; null without an owner or a number.</summary>
public sealed record OrderRestaurantResponse(int Id, string Name, string? KitchenPhoneNumber)
{
    public static OrderRestaurantResponse From(AdminOrderRestaurant restaurant) =>
        new(restaurant.Id, restaurant.Name, restaurant.KitchenPhoneNumber);
}

public sealed record OrderAddressResponse(string Street, string City, string BuildingNumber, string? Floor)
{
    public static OrderAddressResponse From(AdminOrderAddress address) =>
        new(address.Street, address.City, address.BuildingNumber, address.Floor);
}

public sealed record OrderFulfillmentResponse(
    OrderFulfillmentStatus Status,
    DateTime PlacedAt,
    DateTime AcceptanceDeadline,
    DateTime? AcceptedAt,
    DateTime? PreparingAt,
    DateTime? ReadyAt,
    DateTime? HandedOverAt,
    DateTime? RejectedAt,
    DateTime? CancelledAt)
{
    public static OrderFulfillmentResponse From(AdminOrderFulfillment fulfillment) =>
        new(
            fulfillment.Status,
            fulfillment.PlacedAt,
            fulfillment.AcceptanceDeadline,
            fulfillment.AcceptedAt,
            fulfillment.PreparingAt,
            fulfillment.ReadyAt,
            fulfillment.HandedOverAt,
            fulfillment.RejectedAt,
            fulfillment.CancelledAt);
}

public sealed record OrderDeliveryResponse(
    int Id,
    DeliveryStatus Status,
    DateTime? AssignedAt,
    DateTime? ArrivedAtRestaurantAt,
    DateTime? PickedUpAt,
    DateTime? OutForDeliveryAt,
    DateTime? DeliveredAt,
    DateTime? CancelledAt,
    DateTime? FailedAt)
{
    public static OrderDeliveryResponse From(AdminOrderDelivery delivery) =>
        new(
            delivery.Id,
            delivery.Status,
            delivery.AssignedAt,
            delivery.ArrivedAtRestaurantAt,
            delivery.PickedUpAt,
            delivery.OutForDeliveryAt,
            delivery.DeliveredAt,
            delivery.CancelledAt,
            delivery.FailedAt);
}
