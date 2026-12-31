namespace Talabat.Application.DeliveryAgents.SendAgent;

/// <summary>The delivery the agent now holds, and the agent who was released for it, if one was.</summary>
public sealed record SentAgent(int DeliveryId, int OrderId, int AgentId, int? ReleasedAgentId);
