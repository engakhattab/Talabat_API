using Talabat.Domain.Aggregates.RecordEntries;

namespace Talabat.Application.RecordEntries;

/// <summary>
/// What to show of the Record; every value given narrows the list. <paramref name="PersonId"/> matches what that person
/// did and what was done about them. <paramref name="From"/> is included and <paramref name="To"/> is not; both are UTC.
/// </summary>
public sealed record RecordFilter(
    int? PersonId = null,
    int? OrderId = null,
    int? RestaurantId = null,
    RecordAction? Action = null,
    DateTime? From = null,
    DateTime? To = null);
