using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Talabat.Delivery.API.Tests.Infrastructure;

/// <summary>
/// Holds one save at a chosen point until the test lets it go, so "something else happened in between" is certain
/// rather than lucky. Idle unless a test asks for a hold.
/// </summary>
public sealed class SaveGate : SaveChangesInterceptor
{
    private Hold? _beforeWriting;
    private Hold? _beforeCommit;

    /// <summary>Holds the next save after its rows were read and before any of them is written.</summary>
    public Hold HoldNextSaveBeforeWriting() => _beforeWriting = new Hold();

    /// <summary>Holds the next save after its rows were written, and are locked, and before they are committed.</summary>
    public Hold HoldNextSaveBeforeCommit() => _beforeCommit = new Hold();

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await WaitAsync(Interlocked.Exchange(ref _beforeWriting, null));
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        await WaitAsync(Interlocked.Exchange(ref _beforeCommit, null));
        return result;
    }

    private static Task WaitAsync(Hold? hold) => hold?.WaitForReleaseAsync() ?? Task.CompletedTask;

    public sealed class Hold
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes when the save has arrived and is being held.</summary>
        public Task Reached => _reached.Task.WaitAsync(Timeout);

        public void Release() => _released.TrySetResult();

        internal Task WaitForReleaseAsync()
        {
            _reached.TrySetResult();
            return _released.Task.WaitAsync(Timeout);
        }
    }
}
