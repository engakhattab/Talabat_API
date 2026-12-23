using System.Reflection;
using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Infrastructure.Identity;

namespace Talabat.Identity.Tests;

/// <summary>
/// A test double for a race between two people signing up with one email: before the real
/// <see cref="IUserCapabilityService.RegisterCustomerAsync"/> runs, another customer with the same email is registered
/// in a scope of its own (so it is committed), exactly as if their request had finished first. Every other member
/// goes straight to the real service.
/// </summary>
public class RacingCapabilityService : DispatchProxy
{
    private IUserCapabilityService _inner = null!;
    private IServiceScopeFactory _scopes = null!;

    public static IUserCapabilityService Create(IUserCapabilityService inner, IServiceScopeFactory scopes)
    {
        var proxy = Create<IUserCapabilityService, RacingCapabilityService>();
        var racing = (RacingCapabilityService)(object)proxy;
        racing._inner = inner;
        racing._scopes = scopes;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IUserCapabilityService.RegisterCustomerAsync))
        {
            return RaceThenRegisterAsync(targetMethod, args!);
        }

        return targetMethod!.Invoke(_inner, args);
    }

    private async Task<UseCaseResult<int>> RaceThenRegisterAsync(MethodInfo method, object?[] args)
    {
        var email = (string)args[0]!;
        using (var scope = _scopes.CreateScope())
        {
            var other = ActivatorUtilities.CreateInstance<UserCapabilityService>(scope.ServiceProvider);
            var first = await other
                .RegisterCustomerAsync(email, "Other-Passw0rd!", "Someone Else", 40, null);
            if (!first.IsSuccess)
            {
                throw new InvalidOperationException($"The racing registration failed: {first.Error?.Message}");
            }
        }

        return await (Task<UseCaseResult<int>>)method.Invoke(_inner, args)!;
    }
}
