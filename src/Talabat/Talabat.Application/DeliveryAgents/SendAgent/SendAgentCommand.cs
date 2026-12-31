namespace Talabat.Application.DeliveryAgents.SendAgent;

/// <summary>An Admin sends the agent to the order's delivery.</summary>
public sealed record SendAgentCommand(int OrderId, int AdminId, int AgentId);
