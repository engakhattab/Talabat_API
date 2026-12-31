namespace Talabat.Admin.API.Contracts.Orders;

/// <summary><c>releasedAgentId</c> is the agent who gave the delivery up for this one; null when nobody did.</summary>
public sealed record SendAgentResponse(
    int OrderId,
    int DeliveryId,
    int AgentId,
    int? ReleasedAgentId,
    string DeliveryStatus);
