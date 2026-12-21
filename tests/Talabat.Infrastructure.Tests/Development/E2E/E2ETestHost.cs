using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Talabat.Application;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Development.E2E;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Infrastructure.Tests.Development.E2E;

/// <summary>The accounts one E2E test class provisions; each class uses its own so databases never collide.</summary>
internal sealed record E2ETestAccounts(
    string Marker,
    string CustomerEmail,
    string AdminEmail,
    string AgentEmail,
    string Password,
    string? OwnerEmail = null);

/// <summary>
/// Builds the same service graph the hosts use (Application + Infrastructure + ASP.NET Core Identity) against a
/// test database, so tests drive the real use cases in-process, with the E2E provisioner configured.
/// </summary>
internal static class E2ETestHost
{
    /// <summary>The marker-owned fixture Customer that owns the Delivery fixture orders (prepare-delivery).</summary>
    public const string DeliveryCustomerEmail = "e2e.delivery.customer@talabat.test";

    public static ServiceProvider CreateProvider(
        string connectionString,
        string environment,
        E2ETestAccounts accounts,
        bool withOwnerPassword = true)
    {
        var marker = accounts.Marker;
        var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:TalabatDb"] = connectionString,
                ["E2E_CUSTOMER_EMAIL"] = accounts.CustomerEmail,
                ["E2E_CUSTOMER_PASSWORD"] = accounts.Password,
                ["E2E_ADMIN_PASSWORD"] = accounts.Password,
                ["E2E_AGENT_PASSWORD"] = accounts.Password,
                ["E2E:Provisioning:Enabled"] = "true",
                ["E2E:Provisioning:Marker"] = marker,
                ["E2E:Provisioning:CustomerEmailMarker"] = "e2e",
                ["E2E:Provisioning:DisplayName"] = $"Talabat E2E Test Customer [{marker}]",
                ["E2E:Provisioning:Age"] = "30",
                ["E2E:Provisioning:AdminEmail"] = accounts.AdminEmail,
                ["E2E:Provisioning:DeliveryAgentEmail"] = accounts.AgentEmail,
                ["E2E:Provisioning:DeliveryFixtureCustomerEmail"] = DeliveryCustomerEmail,
                ["E2E:Provisioning:DefaultAddress:Label"] = $"E2E Default Address [{marker}]",
                ["E2E:Provisioning:DefaultAddress:City"] = "Cairo",
                ["E2E:Provisioning:DefaultAddress:BuildingNumber"] = "TEST-A",
                ["E2E:Provisioning:AlternateAddress:Label"] = $"E2E Alternate Address [{marker}]",
                ["E2E:Provisioning:AlternateAddress:City"] = "Giza",
                ["E2E:Provisioning:AlternateAddress:BuildingNumber"] = "TEST-B",
                ["E2E:Provisioning:Catalog:RestaurantName"] = $"Talabat E2E Restaurant [{marker}]",
                ["E2E:Provisioning:Catalog:HappyProductName"] = $"E2E Happy Product [{marker}]",
                ["E2E:Provisioning:Catalog:HappyProductPrice"] = "125.00",
                ["E2E:Provisioning:Catalog:NegativeProductName"] = $"E2E Negative Product [{marker}]",
                ["E2E:Provisioning:Catalog:NegativeProductPrice"] = "95.00"
            };

        // The test Restaurant Owner (P6-T2) is provisioned only for test classes that name one.
        if (accounts.OwnerEmail is not null)
        {
            settings["E2E:Provisioning:RestaurantOwnerEmail"] = accounts.OwnerEmail;
            if (withOwnerPassword)
            {
                settings["E2E_OWNER_PASSWORD"] = accounts.Password;
            }
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(environment));
        services.AddDataProtection();
        services.AddApplication();
        services.AddInfrastructure(configuration);
        services.AddIdentityCore<User>()
            .AddRoles<IdentityRole<int>>()
            .AddEntityFrameworkStores<TalabatDbContext>()
            .AddDefaultTokenProviders();

        return services.BuildServiceProvider();
    }

    public static async Task<E2EProvisioningResult> PrepareAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider
            .GetRequiredService<IE2EProvisioner>()
            .ExecuteAsync(E2EProvisioningOperation.Prepare);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }

        public string ApplicationName { get; set; } = "Talabat.Infrastructure.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
