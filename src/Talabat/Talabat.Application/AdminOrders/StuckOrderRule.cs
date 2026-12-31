namespace Talabat.Application.AdminOrders;

public sealed class StuckOrderRule
{
    public StuckOrderRule(StuckOrderLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
    }

    public IQueryable<StuckOrder> Among(IQueryable<StuckOrderFacts> orders, DateTime now) =>
        Enumerable.Empty<StuckOrder>().AsQueryable();
}
