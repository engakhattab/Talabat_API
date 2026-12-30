using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.Aggregates.Catalog;

namespace Talabat.Infrastructure.Persistence.Configurations;

internal sealed class RecordEntryConfiguration : IEntityTypeConfiguration<RecordEntry>
{
    public void Configure(EntityTypeBuilder<RecordEntry> builder)
    {
        // No check on Action: later Phase 8 tickets add actions, and each would need a migration to widen it.
        builder.ToTable(
            "RecordEntries",
            table =>
            {
                table.HasCheckConstraint("CK_RecordEntries_Actor", "[Actor] IN (1, 2, 3)");
                table.HasCheckConstraint(
                    "CK_RecordEntries_ActorId",
                    "([Actor] = 3 AND [ActorId] IS NULL) OR ([Actor] <> 3 AND [ActorId] IS NOT NULL)");
            });

        builder.ConfigureIdentityKey();

        builder.Property(entry => entry.OccurredAt).HasColumnType("datetime2").IsRequired();
        builder.Property(entry => entry.Actor).HasConversion<int>().IsRequired();
        builder.Property(entry => entry.Action).HasConversion<int>().IsRequired();
        builder.Property(entry => entry.ReasonCode).HasConversion<int?>();
        builder.Property(entry => entry.Note).HasMaxLength(RecordEntry.MaxNoteLength);

        builder.HasOne<User>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(entry => entry.PersonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Order>().WithMany().HasForeignKey(entry => entry.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Delivery>().WithMany().HasForeignKey(entry => entry.DeliveryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Restaurant>().WithMany().HasForeignKey(entry => entry.RestaurantId)
            .OnDelete(DeleteBehavior.Restrict);

        // The list is read newest first.
        builder.HasIndex(entry => entry.OccurredAt);
    }
}
