using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.DeliveryAgents;

/// <summary>
/// What an agent needs to know about the order behind a delivery before and while carrying it (Phase 6b B2): the cash
/// to collect, read from the stored order total (never recomputed from today's menu), and the number of dishes.
/// </summary>
internal sealed record DeliveryOrderSummary(decimal Total, int DishCount)
{
    public static DeliveryOrderSummary Of(Order order) => new(order.GetTotal().Amount, order.CountDishes());
}

/// <summary>
/// Reads the order behind a delivery. A delivery is created only from an order, so one whose order is missing is
/// corrupt data: it is reported loudly, naming the order, never as "not found".
/// </summary>
internal static class DeliveryOrderLookup
{
    public static async Task<DeliveryOrderSummary> GetRequiredSummaryAsync(
        this IOrderRepository repository,
        Delivery delivery,
        CancellationToken cancellationToken)
    {
        var order = await repository.GetByIdAsync(delivery.OrderId, cancellationToken)
            ?? throw MissingOrder(delivery);
        return DeliveryOrderSummary.Of(order);
    }

    /// <summary>One read for a whole list of deliveries.</summary>
    public static async Task<IReadOnlyDictionary<int, DeliveryOrderSummary>> GetSummariesByOrderAsync(
        this IOrderRepository repository,
        IReadOnlyCollection<Delivery> deliveries,
        CancellationToken cancellationToken)
    {
        var orders = await repository.GetByIdsAsync(
            deliveries.Select(delivery => delivery.OrderId).Distinct().ToList(),
            cancellationToken);
        return orders.ToDictionary(order => order.Id, DeliveryOrderSummary.Of);
    }

    public static DeliveryOrderSummary RequiredSummaryFor(
        this IReadOnlyDictionary<int, DeliveryOrderSummary> summaryByOrder,
        Delivery delivery)
    {
        return summaryByOrder.TryGetValue(delivery.OrderId, out var summary)
            ? summary
            : throw MissingOrder(delivery);
    }

    private static InvalidOperationException MissingOrder(Delivery delivery) =>
        new($"Delivery {delivery.Id} has no order {delivery.OrderId}.");
}
