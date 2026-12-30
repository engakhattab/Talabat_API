using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Infrastructure.Persistence.Configurations;

internal sealed class AvailabilityPeriodConfiguration : IEntityTypeConfiguration<AvailabilityPeriod>
{
    public void Configure(EntityTypeBuilder<AvailabilityPeriod> builder)
    {
        builder.ToTable(
            "AvailabilityPeriods",
            table => table.HasCheckConstraint("CK_AvailabilityPeriods_State", "[State] IN (1, 2, 3, 4)"));

        builder.ConfigureIdentityKey();

        builder.Property(period => period.State).HasConversion<int>().IsRequired();
        builder.Property(period => period.StartedAt).HasColumnType("datetime2").IsRequired();
        builder.Property(period => period.LastSeenAt).HasColumnType("datetime2");
        builder.Property(period => period.EndedAt).HasColumnType("datetime2");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(period => period.AgentId)
            .OnDelete(DeleteBehavior.Restrict);

        // At most one open period per agent. AvailabilityLog names this index in its SQL.
        builder.HasIndex(period => period.AgentId)
            .IsUnique()
            .HasFilter("[EndedAt] IS NULL")
            .HasDatabaseName(AvailabilityLog.OpenPeriodIndex);
    }
}
