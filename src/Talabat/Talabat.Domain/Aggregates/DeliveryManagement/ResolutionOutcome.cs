using System.Text.Json.Serialization;

namespace Talabat.Domain.Aggregates.DeliveryManagement;

/// <summary>How a delivery failure was settled (spec 014 "Acting for others"). Stored as a number.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResolutionOutcome
{
    CustomerReordered = 1,
    CustomerNoLongerWantsIt = 2,
    CustomerNotReached = 3,
    Other = 4
}
