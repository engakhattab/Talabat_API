using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Interfaces;

namespace Talabat.Infrastructure.Persistence.Repositories;

public sealed class RecordEntryRepository : IRecordEntryRepository
{
    private readonly TalabatDbContext _dbContext;

    public RecordEntryRepository(TalabatDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task AddAsync(RecordEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        await _dbContext.RecordEntries.AddAsync(entry, cancellationToken);
    }
}
