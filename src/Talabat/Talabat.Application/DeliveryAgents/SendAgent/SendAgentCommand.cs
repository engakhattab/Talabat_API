namespace Talabat.Application.DeliveryAgents.SendAgent;

/// <summary>
/// An Admin sends the agent to the order's delivery. <paramref name="ReleaseAgentId"/> names the agent the Admin saw
/// holding it, who is released in the same step; it is null when the Admin saw nobody.
/// </summary>
public sealed record SendAgentCommand(int OrderId, int AdminId, int AgentId, int? ReleaseAgentId);
