using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.RecordEntries;

/// <summary>One entry of the Record: who did what, when, to whom and why. <c>actorId</c> is null for the operator.</summary>
public sealed record RecordEntryResponse(
    int Id,
    DateTime OccurredAt,
    RecordActor Actor,
    int? ActorId,
    RecordAction Action,
    int? OrderId,
    int? DeliveryId,
    int? RestaurantId,
    int? PersonId,
    FulfillmentReasonCode? ReasonCode,
    string? Note);

/// <summary>A page of the Record, newest first; <c>totalCount</c> counts every page.</summary>
public sealed record RecordPageResponse(
    IReadOnlyList<RecordEntryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
