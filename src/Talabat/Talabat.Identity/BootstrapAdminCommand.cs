using Talabat.Application.Abstractions;
using Talabat.Infrastructure.Identity;

namespace Talabat.Identity;

/// <summary>
/// <c>--bootstrap-admin &lt;email&gt;</c>: makes an existing account the first Admin (spec 014 "The first Admin"). Unlike
/// the E2E commands it has no environment guard, because a new production system needs it.
/// </summary>
internal sealed record BootstrapAdminCommand(bool IsRequested, string? Email, string? Error)
{
    private const string Flag = "--bootstrap-admin";

    private const string Usage = "Use --bootstrap-admin <email>, with no other arguments.";

    public static BootstrapAdminCommand Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!args.Contains(Flag, StringComparer.OrdinalIgnoreCase))
        {
            return new BootstrapAdminCommand(false, null, null);
        }

        var isValid = args.Length == 2
            && string.Equals(args[0], Flag, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(args[1])
            && !args[1].StartsWith("--", StringComparison.Ordinal);

        return isValid
            ? new BootstrapAdminCommand(true, args[1], null)
            : new BootstrapAdminCommand(true, null, Usage);
    }

    /// <summary>Returns 0 when the account became an Admin, 1 when it was refused or something failed.</summary>
    public async Task<int> RunAsync(IServiceProvider services, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        try
        {
            await using var scope = services.CreateAsyncScope();

            // A new database has no roles until the host has started once.
            await IdentityDataSeeder.SeedRolesAsync(scope.ServiceProvider);

            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            var result = await capabilities.BootstrapFirstAdminAsync(Email!);

            if (!result.IsSuccess)
            {
                error.WriteLine($"Admin bootstrap refused [{result.Error!.Code}]: {result.Error.Message}");
                return 1;
            }

            output.WriteLine($"User {result.Value} is an Admin now and must sign in again.");
            return 0;
        }
        catch (Exception exception)
        {
            // Only the type: a database error's message can carry data or connection details.
            error.WriteLine($"Admin bootstrap failed [{exception.GetType().Name}]. It is safe to run it again.");
            return 1;
        }
    }
}
