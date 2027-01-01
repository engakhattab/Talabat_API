using Talabat.Domain.Aggregates.Users;

namespace Talabat.Domain.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(
        int userId,
        CancellationToken ct = default);

    Task<User?> GetByIdReadOnlyAsync(
        int userId,
        CancellationToken ct = default);

    Task<User?> GetByIdWithAddressesAsync(
        int userId,
        CancellationToken ct = default);

    /// <summary>The agent's open availability period, or null for someone who has none.</summary>
    Task<AvailabilityPeriod?> GetOpenAvailabilityPeriodReadOnlyAsync(
        int agentId,
        CancellationToken ct = default);

    Task<IReadOnlyCollection<User>> GetAvailableAgentsAsync(
        CancellationToken ct = default);

    Task<IReadOnlyCollection<User>> GetDeliveryAgentApplicationsReadOnlyAsync(
        AgentApprovalStatus status,
        CancellationToken ct = default);

    void Update(User user);
}
