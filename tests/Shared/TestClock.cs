using Talabat.Application.Abstractions;

namespace Talabat.Tests.Shared;

/// <summary>
/// The platform's clock, moved by the test instead of by waiting. It follows the real time until a test sets it, so the
/// tests that arrange their data with the real time keep working.
/// </summary>
public sealed class TestClock : IClock
{
    private readonly object _gate = new();
    private DateTime? _utcNow;

    public DateTime UtcNow
    {
        get
        {
            lock (_gate)
            {
                return _utcNow ?? DateTime.UtcNow;
            }
        }
    }

    public void Set(DateTime utcNow)
    {
        lock (_gate)
        {
            _utcNow = utcNow;
        }
    }
}
