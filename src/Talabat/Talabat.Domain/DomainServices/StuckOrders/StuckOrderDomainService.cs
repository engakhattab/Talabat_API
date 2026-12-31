namespace Talabat.Domain.DomainServices.StuckOrders;

public sealed class StuckOrderDomainService
{
    public StuckOrderDomainService(StuckOrderLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
    }

    public StuckOrder? Find(StuckOrderFacts order, DateTime now) => null;
}
