using System.Text.Json.Serialization;

namespace Talabat.Domain.Aggregates.Users;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AgentApprovalStatus
{
    PendingApproval = 1,
    Approved = 2,
    Rejected = 3
}
