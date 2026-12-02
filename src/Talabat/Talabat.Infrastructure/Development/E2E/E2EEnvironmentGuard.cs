using Microsoft.Extensions.Hosting;

namespace Talabat.Infrastructure.Development.E2E;

/// <summary>Every E2E provisioning operation runs only in Development or E2E, and only when enabled.</summary>
internal static class E2EEnvironmentGuard
{
    public static void EnsureAllowed(IHostEnvironment environment, E2EProvisioningOptions options)
    {
        if (string.Equals(environment.EnvironmentName, Environments.Production, StringComparison.OrdinalIgnoreCase))
        {
            throw new E2EProvisioningException(
                "unsupported_environment",
                "E2E provisioning is not permitted in Production.");
        }

        if (!string.Equals(environment.EnvironmentName, Environments.Development, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(environment.EnvironmentName, "E2E", StringComparison.OrdinalIgnoreCase))
        {
            throw new E2EProvisioningException(
                "unsupported_environment",
                "E2E provisioning requires the Development or E2E environment.");
        }

        if (!options.Enabled)
        {
            throw new E2EProvisioningException(
                "provisioning_disabled",
                "E2E provisioning is disabled by configuration.");
        }
    }
}
