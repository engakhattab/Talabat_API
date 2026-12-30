using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.Tests.TestDoubles;

public sealed class FakeRecordEntryRepository : IRecordEntryRepository
{
    public List<RecordEntry> Entries { get; } = [];

    public Task AddAsync(RecordEntry entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }
}
