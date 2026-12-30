using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.RecordEntries;

/// <summary>One entry of the Record as it is read.</summary>
public sealed record RecordEntryDto(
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
    string? Note,
    string? ActorName,
    string? PersonName,
    string? RestaurantName);
