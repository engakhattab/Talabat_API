using System.Text.Json.Serialization;

namespace Talabat.Domain.Aggregates.Users;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeliveryAgentStatus
{
    Offline = 1,
    Available = 2,
    Busy = 3,
    Suspended = 4
}
