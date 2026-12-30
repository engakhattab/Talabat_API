using System.Text.Json.Serialization;

namespace Talabat.Domain.Aggregates.RecordEntries;

/// <summary>Who did what an entry of the Record says. The operator runs a command on the server and has no account.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecordActor
{
    Admin = 1,
    DeliveryAgent = 2,
    Operator = 3
}
