using Talabat.Domain.Aggregates.Users;

namespace Talabat.Application.AdminAgents;

/// <summary>One approved Delivery Agent. <paramref name="LastSeenAt"/> is the open availability period's.</summary>
public sealed record AdminAgentSummary(
    int Id,
    string FullName,
    string? PhoneNumber,
    string? Email,
    VehicleType? VehicleType,
    DeliveryAgentStatus Status,
    DateTime? LastSeenAt);
