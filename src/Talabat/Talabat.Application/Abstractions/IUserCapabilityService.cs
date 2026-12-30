using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Application.Abstractions;

public interface IUserCapabilityService
{
    Task<UseCaseResult<int>> RegisterCustomerAsync(
        string email,
        string password,
        string fullName,
        int age,
        string? phoneNumber,
        CancellationToken ct = default);

    Task<UseCaseResult<int>> RegisterDeliveryAgentApplicantAsync(
        string email,
        string password,
        string fullName,
        VehicleType vehicleType,
        string? phoneNumber,
        CancellationToken ct = default);

    Task<UseCaseResult<int>> GrantCustomerCapabilityAsync(
        int userId,
        string fullName,
        int age,
        string? phoneNumber,
        CancellationToken ct = default);

    /// <summary>
    /// Grants the Restaurant Owner capability (idempotent), keeps the RestaurantOwner role in step with it and
    /// refreshes the security stamp when anything changed.
    /// </summary>
    Task<UseCaseResult<int>> GrantRestaurantOwnerAsync(
        int userId,
        CancellationToken ct = default);

    // The Admin's four actions on a delivery agent each write their own entry in the Record (ADR-0003).

    Task<UseCaseResult<int>> ApproveDeliveryAgentAsync(
        int userId,
        int adminId,
        CancellationToken ct = default);

    Task<UseCaseResult<int>> RejectDeliveryAgentAsync(
        int userId,
        int adminId,
        CancellationToken ct = default);

    /// <summary>A suspension needs a note; without one it is refused before the user is looked at.</summary>
    Task<UseCaseResult<int>> SuspendDeliveryAgentAsync(
        int userId,
        int adminId,
        string? note,
        CancellationToken ct = default);

    Task<UseCaseResult<int>> ReactivateDeliveryAgentAsync(
        int userId,
        int adminId,
        CancellationToken ct = default);

    /// <summary>
    /// Makes the account with this email the first Admin, and records it as the operator's act. Refused while any
    /// Admin is active. Never touches the password.
    /// </summary>
    Task<UseCaseResult<int>> BootstrapFirstAdminAsync(
        string email,
        CancellationToken ct = default);

    Task<UseCaseResult<int>> DeactivateUserAsync(
        int userId,
        CancellationToken ct = default);

    Task<UseCaseResult<int>> SoftDeleteUserAsync(
        int userId,
        string? deletedBy,
        CancellationToken ct = default);
}
