using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Talabat.Application.Abstractions;

namespace Talabat.Api.Shared.Auth;

/// <summary>
/// Re-reads the caller's capability from the database on every request, so a revoked capability or a deactivated
/// account is refused (403) at once, even while the token is still valid.
/// </summary>
public sealed class PersistedCapabilityHandler : AuthorizationHandler<PersistedCapabilityRequirement>
{
    private readonly ICurrentUserCapabilityResolver _resolver;

    public PersistedCapabilityHandler(ICurrentUserCapabilityResolver resolver)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PersistedCapabilityRequirement requirement)
    {
        var subject = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.User.FindFirstValue("sub");

        if (!int.TryParse(subject, out var userId) || userId <= 0)
        {
            return;
        }

        var userType = await _resolver.GetActiveUserTypeAsync(userId);

        if (userType.HasFlag(requirement.Capability))
        {
            context.Succeed(requirement);
        }
    }
}
