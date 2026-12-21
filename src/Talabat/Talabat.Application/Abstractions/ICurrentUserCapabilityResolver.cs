using Talabat.Domain.Aggregates.Users;

namespace Talabat.Application.Abstractions;

public interface ICurrentUserCapabilityResolver
{
    Task<UserType> GetUserTypeAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// The stored capabilities of an active, not deleted user; <see cref="UserType.None"/> for anyone else.
    /// </summary>
    Task<UserType> GetActiveUserTypeAsync(int userId, CancellationToken ct = default);
}
