using Talabat.Domain.Aggregates.RecordEntries;

namespace Talabat.Domain.Interfaces;

/// <summary>Adds to the Record. There is no way to change or remove an entry; reading is a query service's job.</summary>
public interface IRecordEntryRepository
{
    Task AddAsync(RecordEntry entry, CancellationToken cancellationToken = default);
}
