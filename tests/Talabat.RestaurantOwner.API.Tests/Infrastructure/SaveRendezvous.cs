using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Talabat.RestaurantOwner.API.Tests.Infrastructure;

/// <summary>
/// Holds each save, once armed, until two of them have arrived. Both requests have then loaded the same row versions
/// before either writes, which is exactly the lost-update race; without it the outcome would depend on timing.
/// </summary>
public sealed class SaveRendezvous : SaveChangesInterceptor
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private TaskCompletionSource? _bothArrived;
    private int _arrived;

    public void Arm()
    {
        lock (_gate)
        {
            _arrived = 0;
            _bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void Disarm()
    {
        lock (_gate)
        {
            _bothArrived?.TrySetResult();
            _bothArrived = null;
        }
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        TaskCompletionSource? bothArrived;
        lock (_gate)
        {
            bothArrived = _bothArrived;
            if (bothArrived is not null && ++_arrived == 2)
            {
                bothArrived.TrySetResult();
            }
        }

        if (bothArrived is not null)
        {
            await bothArrived.Task.WaitAsync(Timeout, cancellationToken);
        }

        return result;
    }
}
