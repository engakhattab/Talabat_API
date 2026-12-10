using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Talabat.Infrastructure.Persistence.Configurations;

/// <summary>
/// Every timestamp is written as UTC into a <c>datetime2</c> column, which keeps no time zone. EF Core would read it
/// back as <see cref="DateTimeKind.Unspecified"/>, and System.Text.Json then writes it without an offset, so a browser
/// reads a UTC instant as local time. This converter marks every value read back as UTC. The written value is left
/// unchanged, so the column type and the stored data stay the same.
/// </summary>
internal sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
    }
}
