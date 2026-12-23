using Talabat.Application.Ordering.Models;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.Ordering;

namespace Talabat.Application.Ordering.Mapping;

public static class OrderMapper
{
    public static OrderSummary ToSummary(Order order, CustomerOrderProgress progress)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(progress);

        return new OrderSummary(
            order.Id,
            order.RestaurantId,
            order.RestaurantName,
            order.CreatedAt,
            order.TotalAmount,
            order.Items.Sum(item => item.Quantity),
            progress.Status,
            progress.DeliveryAgentAssigned);
    }

    public static OrderDetails ToDetails(
        Order order,
        CustomerOrderProgress progress,
        OrderTimeline timeline,
        string? deliveryAgentFirstName)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(timeline);

        var address = new OrderDeliveryAddress(
            order.DeliveryAddress.Street,
            order.DeliveryAddress.City,
            order.DeliveryAddress.BuildingNumber,
            order.DeliveryAddress.Floor);

        var items = order.Items
            .Select(item => new OrderLineItem(
                item.ProductId,
                item.ProductName,
                item.UnitPrice,
                item.Quantity,
                item.LineTotal))
            .ToList()
            .AsReadOnly();

        return new OrderDetails(
            order.Id,
            order.CustomerId,
            order.RestaurantId,
            order.RestaurantName,
            order.CreatedAt,
            address,
            items,
            order.TotalAmount,
            progress.Status,
            progress.DeliveryAgentAssigned,
            progress.CancelledBy,
            progress.ReasonCode,
            timeline,
            deliveryAgentFirstName);
    }

    /// <summary>
    /// The first word of a full name: what a Customer may know of their Delivery Agent (frontend spec 008, D13). The
    /// same rule as the Restaurant Owner's order queries: everything before the first space, or the whole name.
    /// </summary>
    public static string FirstNameOf(string fullName)
    {
        ArgumentNullException.ThrowIfNull(fullName);

        var trimmed = fullName.Trim();
        var space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }
}
