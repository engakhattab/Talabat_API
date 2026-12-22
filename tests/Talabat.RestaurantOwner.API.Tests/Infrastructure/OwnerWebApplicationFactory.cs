using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;

namespace Talabat.RestaurantOwner.API.Tests.Infrastructure;

/// <summary>
/// The Owner host over its own SQL Server database, with the test authentication handler in place of JWT (prior art:
/// the Admin API factory). The clock is fixed so "open now" is deterministic: 10:00 UTC is 12:00 in Cairo in December.
/// Each test arranges its own owners and restaurants, so tests sharing one factory never see each other's data.
/// </summary>
public sealed class OwnerWebApplicationFactory : WebApplicationFactory<Program>
{
    public static readonly DateTime FixedUtcNow = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);

    private string? _connectionString;

    /// <summary>Makes two requests' saves meet, so a write race is certain rather than lucky. Idle unless armed.</summary>
    public SaveRendezvous SaveRendezvous { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var provider = services.BuildServiceProvider();
            var configuration = provider.GetRequiredService<IConfiguration>();
            _connectionString = new SqlConnectionStringBuilder(configuration.GetConnectionString("TalabatDb"))
            {
                InitialCatalog = $"TalabatTest_Owner_{Guid.NewGuid():N}"
            }.ConnectionString;
            var descriptor = services.Single(d => d.ServiceType == typeof(DbContextOptions<TalabatDbContext>));
            services.Remove(descriptor);
            services.AddDbContext<TalabatDbContext>((serviceProvider, options) =>
            {
                options.UseSqlServer(_connectionString);
                var interceptor = serviceProvider.GetService<Talabat.Infrastructure.Persistence.Auditing.AuditableEntitySaveChangesInterceptor>();
                if (interceptor is not null) options.AddInterceptors(interceptor);
                options.AddInterceptors(SaveRendezvous);
            });
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(new FixedClock(FixedUtcNow));
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthHandler.AuthenticationScheme;
                options.DefaultChallengeScheme = TestAuthHandler.AuthenticationScheme;
            }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.AuthenticationScheme, _ => { });
        });
        builder.UseEnvironment("Development");
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Database.Migrate();
        IdentityDataSeeder.SeedRolesAsync(scope.ServiceProvider).GetAwaiter().GetResult();
        return host;
    }

    /// <summary>A client whose test token carries <paramref name="subject"/>, the roles and the scope given.</summary>
    public HttpClient CreateAuthenticatedClient(int subject, string roles = "RestaurantOwner", string scope = "owner.api")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, roles);
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, scope);
        return client;
    }

    /// <summary>Creates a stored user holding exactly <paramref name="capabilities"/>.</summary>
    public async Task<int> CreateUserAsync(UserType capabilities, string fullName = "Owner Test User")
    {
        _ = Services; // make sure the host (and its database) exists
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();

        var email = $"{Guid.NewGuid():N}@test.com";
        var user = User.Register(email, email, fullName);
        var created = await users.CreateAsync(user, "Password1!");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        db.Entry(user).Property(nameof(User.UserType)).CurrentValue = capabilities;
        await db.SaveChangesAsync();
        return user.Id;
    }

    /// <summary>Changes a stored user's capabilities, as a revocation would.</summary>
    public async Task SetCapabilitiesAsync(int userId, UserType capabilities)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        db.Entry(user).Property(nameof(User.UserType)).CurrentValue = capabilities;
        await db.SaveChangesAsync();
    }

    public async Task<int> CreateRestaurantAsync(
        int? ownerId,
        string? name = null,
        bool listed = true,
        TimeOnly? opensAt = null,
        TimeOnly? closesAt = null,
        string description = "A restaurant made by a test.",
        Address? pickupAddress = null)
    {
        _ = Services;
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = new Restaurant(
            name ?? $"Restaurant {Guid.NewGuid():N}",
            description,
            null,
            new TimeRange(opensAt ?? new TimeOnly(9, 0), closesAt ?? new TimeOnly(23, 0)),
            pickupAddress ?? new Address("1 Test Street", "Cairo", "1"),
            listed);
        if (ownerId is { } owner) restaurant.AssignOwner(owner);
        db.Add(restaurant);
        await db.SaveChangesAsync();
        return restaurant.Id;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _connectionString is not null)
        {
            try
            {
                var databaseName = new SqlConnectionStringBuilder(_connectionString).InitialCatalog;
                var master = new SqlConnectionStringBuilder(_connectionString) { InitialCatalog = "master" };
                using var connection = new SqlConnection(master.ConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"IF DB_ID(N'{databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]; END";
                command.ExecuteNonQuery();
            }
            catch { }
        }
        base.Dispose(disposing);
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; } = utcNow;
    }
}
