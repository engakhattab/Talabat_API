using Talabat.Application.AdminOrders;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.DomainServices.StuckOrders;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>
/// One row of the list of Stuck Orders: the fields of <see cref="OrderSummaryResponse"/>, then the problem, when the
/// step the order is waiting at started and the moment the order became stuck.
/// </summary>
public sealed record StuckOrderSummaryResponse(
    int Id,
    DateTime PlacedAt,
    CustomerOrderStatus Status,
    decimal Total,
    int RestaurantId,
    string RestaurantName,
    int CustomerId,
    string CustomerName,
    int? AgentId,
    string? AgentName,
    StuckOrderProblem Problem,
    DateTime WaitingSince,
    DateTime ProblemBeganAt)
{
    public static StuckOrderSummaryResponse From(StuckOrderSummary stuck) =>
        new(
            stuck.Order.Id,
            stuck.Order.PlacedAt,
            stuck.Order.Status,
            stuck.Order.Total,
            stuck.Order.RestaurantId,
            stuck.Order.RestaurantName,
            stuck.Order.CustomerId,
            stuck.Order.CustomerName,
            stuck.Order.AgentId,
            stuck.Order.AgentName,
            stuck.Problem,
            stuck.WaitingSince,
            stuck.ProblemBeganAt);
}

/// <summary>A page of the Stuck Orders, oldest problem first; <c>totalCount</c> counts every page.</summary>
public sealed record StuckOrderPageResponse(
    IReadOnlyList<StuckOrderSummaryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
