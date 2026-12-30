namespace Talabat.Domain.Aggregates.RecordEntries;

/// <summary>What an entry of the Record is about; an action names only the parts it has.</summary>
public sealed record RecordSubject(
    int? OrderId = null,
    int? DeliveryId = null,
    int? RestaurantId = null,
    int? PersonId = null);
