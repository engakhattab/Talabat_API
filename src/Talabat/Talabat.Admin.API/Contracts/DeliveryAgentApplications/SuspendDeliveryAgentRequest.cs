namespace Talabat.Admin.API.Contracts.DeliveryAgentApplications;

/// <summary>Why the agent is suspended: required, at most 500 characters.</summary>
public sealed record SuspendDeliveryAgentRequest(string? Note);
