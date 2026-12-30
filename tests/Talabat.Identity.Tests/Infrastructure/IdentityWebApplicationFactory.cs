using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Talabat.Application;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Identity.Tests.Infrastructure;

/// <summary>
/// The identity host on a database of its own, in the SQL Server the test collection shares. It never starts a server:
/// in CI each one is a container, and one per test used up the runner's memory.
/// </summary>
public sealed class IdentityWebApplicationFactory : IAsyncLifetime
{
    private readonly SqlServerDatabaseFixture _server;
    private TestDatabase? _database;
    private readonly string _environment;
    private bool _zeroValidationInterval;

    public IdentityWebApplicationFactory(SqlServerDatabaseFixture server, string environment = "Development")
    {
        _server = server;
        _environment = environment;
    }

    public WebApplicationFactory<Program> Factory { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        _database = await _server.CreateDatabaseAsync();

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(
                    ServiceDescriptor => ServiceDescriptor.ServiceType == typeof(DbContextOptions<TalabatDbContext>));
                if (descriptor is not null)
                    services.Remove(descriptor);

                services.AddDbContext<TalabatDbContext>(options =>
                    options.UseSqlServer(_database!.ConnectionString));
                services.AddApplication();
                services.TryAddSingleton<ICurrentUser>(new IdentityStubCurrentUser());

                if (_zeroValidationInterval)
                {
                    var stampDescriptor = services.SingleOrDefault(
                        d => d.ServiceType == typeof(IOptions<SecurityStampValidatorOptions>));
                    if (stampDescriptor is not null)
                        services.Remove(stampDescriptor);

                    services.Configure<SecurityStampValidatorOptions>(options =>
                    {
                        options.ValidationInterval = TimeSpan.Zero;
                    });
                }
            });

            builder.UseEnvironment(_environment);
        });

        using var scope = Factory.Services.CreateScope();
        IdentityDataSeeder.SeedRolesAsync(scope.ServiceProvider).GetAwaiter().GetResult();
    }

    public void ConfigureZeroValidationInterval()
    {
        _zeroValidationInterval = true;
    }

    public async Task DisposeAsync()
    {
        Factory?.Dispose();
        if (_database is not null)
            await _database.DisposeAsync();
    }

    public HttpClient CreateClient() => Factory!.CreateClient();
}

internal sealed class IdentityStubCurrentUser : ICurrentUser
{
    public bool IsAuthenticated => false;
    public int? UserId => null;
    public bool HasCustomerCapability => false;
    public int? CustomerId => null;
    public bool HasDeliveryAgentCapability => false;
    public int? AgentId => null;
}
