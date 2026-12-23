using Microsoft.AspNetCore.Authorization;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Api.Shared.Auth;

/// <summary>
/// The caller's stored account must be active and hold <see cref="Capability"/> now, whatever their token says.
/// </summary>
public sealed class PersistedCapabilityRequirement : IAuthorizationRequirement
{
    public PersistedCapabilityRequirement(UserType capability)
    {
        // Every value "has" the zero flag, so an empty capability would let every caller through.
        ArgumentOutOfRangeException.ThrowIfEqual(capability, UserType.None);

        Capability = capability;
    }

    public UserType Capability { get; }
}
