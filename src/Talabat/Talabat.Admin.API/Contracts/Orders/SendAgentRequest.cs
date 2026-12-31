using System.Text.Json.Serialization;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>
/// <c>agentId</c> is the agent to send. <c>releaseAgentId</c> names the agent who holds the delivery now and is
/// released for them; leave it out for a delivery nobody has claimed.
/// </summary>
public sealed record SendAgentRequest([property: JsonRequired] int AgentId, int? ReleaseAgentId = null);
