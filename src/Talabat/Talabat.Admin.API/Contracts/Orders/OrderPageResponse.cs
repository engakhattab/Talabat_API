using Talabat.Application.AdminOrders;
using Talabat.Application.Ordering.Status;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>One row of the list of orders. <c>agentId</c> and <c>agentName</c> are null before a claim.</summary>
public sealed record OrderSummaryResponse(
    int Id,
    DateTime PlacedAt,
    CustomerOrderStatus Status,
    decimal Total,
    int RestaurantId,
    string RestaurantName,
    int CustomerId,
    string CustomerName,
    int? AgentId,
    string? AgentName)
{
    public static OrderSummaryResponse From(AdminOrderSummary order) =>
        new(
            order.Id,
            order.PlacedAt,
            order.Status,
            order.Total,
            order.RestaurantId,
            order.RestaurantName,
            order.CustomerId,
            order.CustomerName,
            order.AgentId,
            order.AgentName);
}

/// <summary>A page of the orders, newest first; <c>totalCount</c> counts every page.</summary>
public sealed record OrderPageResponse(
    IReadOnlyList<OrderSummaryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
