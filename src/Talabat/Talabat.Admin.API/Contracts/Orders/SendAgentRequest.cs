using System.Text.Json.Serialization;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary><c>agentId</c> is the agent to send.</summary>
public sealed record SendAgentRequest([property: JsonRequired] int AgentId);
