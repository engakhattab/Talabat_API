using Microsoft.AspNetCore.Authorization;

namespace Talabat.Api.Shared.Auth;

public sealed class ScopeRequirement(string scope) : IAuthorizationRequirement
{
    public string Scope { get; } = scope;
}
