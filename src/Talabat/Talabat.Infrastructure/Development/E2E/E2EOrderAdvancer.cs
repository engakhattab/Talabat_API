namespace Talabat.Infrastructure.Development.E2E;

public sealed class E2EOrderAdvancer : IE2EOrderAdvancer
{
    public Task<E2EOrderAdvanceResult> AdvanceAsync(
        int orderId,
        E2EAdvanceTarget target,
        CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }
}
