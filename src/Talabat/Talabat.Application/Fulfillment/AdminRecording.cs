using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.Fulfillment;

/// <summary>
/// The restaurant steps are recorded only when an Admin takes them: a restaurant's own step is not an Admin action
/// (spec 014 "The Record").
/// </summary>
internal static class AdminRecording
{
    public static Task AddIfAdminAsync(
        this IRecordEntryRepository records,
        FulfillmentActor actor,
        RecordAction action,
        DateTime occurredAt,
        RecordSubject about,
        CancellationToken cancellationToken,
        FulfillmentReasonCode? reasonCode = null,
        string? note = null)
    {
        return actor is FulfillmentActor.Admin admin
            ? records.AddAsync(
                RecordEntry.ByAdmin(admin.AdminId, action, occurredAt, about, reasonCode, note),
                cancellationToken)
            : Task.CompletedTask;
    }
}
