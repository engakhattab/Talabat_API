using Talabat.Application.RecordEntries;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.RecordEntries;

/// <summary>
/// One entry of the Record: who did what, when, to whom and why. <c>actorId</c> and <c>actorName</c> are null for the
/// operator. A person who was deleted since is still named.
/// </summary>
public sealed record RecordEntryResponse(
    int Id,
    DateTime OccurredAt,
    RecordActor Actor,
    int? ActorId,
    string? ActorName,
    RecordAction Action,
    int? OrderId,
    int? DeliveryId,
    int? RestaurantId,
    string? RestaurantName,
    int? PersonId,
    string? PersonName,
    FulfillmentReasonCode? ReasonCode,
    string? Note)
{
    public static RecordEntryResponse From(RecordEntryDto entry) =>
        new(
            entry.Id,
            entry.OccurredAt,
            entry.Actor,
            entry.ActorId,
            entry.ActorName,
            entry.Action,
            entry.OrderId,
            entry.DeliveryId,
            entry.RestaurantId,
            entry.RestaurantName,
            entry.PersonId,
            entry.PersonName,
            entry.ReasonCode,
            entry.Note);
}

/// <summary>A page of the Record, newest first; <c>totalCount</c> counts every page.</summary>
public sealed record RecordPageResponse(
    IReadOnlyList<RecordEntryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
