namespace Talabat.Application.DeliveryAgents.SendAgent;

/// <summary>The delivery the agent now holds.</summary>
public sealed record SentAgent(int DeliveryId, int OrderId, int AgentId);
