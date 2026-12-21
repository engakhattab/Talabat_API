using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// Seam 2: signed JWTs through the host's real <c>AddJwtBearer</c> pipeline (prior art: the Customer and Delivery
/// real-token tests). Only the signing key and the metadata source are swapped; audience, issuer, role and scope
/// checks are the host's own.
/// </summary>
public sealed class RealTokenPipelineTests : IClassFixture<RealTokenPipelineTests.Factory>
{
    private const string Issuer = "https://localhost:7237";
    private const string OwnerAudience = "talabat.owner.api";

    private static readonly SymmetricSecurityKey TestSigningKey = new(
        Encoding.UTF8.GetBytes("Talabat-Test-Secret-Key-For-Owner-Real-Pipeline-Tests-2026!"));

    private readonly Factory _factory;

    public RealTokenPipelineTests(Factory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Token_with_the_owner_audience_scope_and_role_is_accepted()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);

        var status = await GetMyRestaurantsAsync(MintToken(ownerId, "RestaurantOwner", "owner.api", OwnerAudience));

        Assert.Equal(HttpStatusCode.OK, status);
    }

    [Theory]
    [InlineData("talabat.admin.api")]
    [InlineData("talabat.customer.api")]
    [InlineData("talabat.delivery.api")]
    public async Task Token_for_another_audience_is_unauthorized(string audience)
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);

        var status = await GetMyRestaurantsAsync(MintToken(ownerId, "RestaurantOwner", "owner.api", audience));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Token_without_the_owner_scope_is_forbidden()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);

        var status = await GetMyRestaurantsAsync(MintToken(ownerId, "RestaurantOwner", "admin.api", OwnerAudience));

        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    [Fact]
    public async Task Token_without_the_owner_role_is_forbidden()
    {
        var customerId = await _factory.CreateUserAsync(UserType.Customer);

        var status = await GetMyRestaurantsAsync(MintToken(customerId, "Customer", "owner.api", OwnerAudience));

        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    [Fact]
    public async Task Valid_owner_token_is_forbidden_once_the_stored_capability_is_gone()
    {
        var userId = await _factory.CreateUserAsync(UserType.Customer);

        var status = await GetMyRestaurantsAsync(MintToken(userId, "RestaurantOwner", "owner.api", OwnerAudience));

        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    [Fact]
    public async Task Expired_token_is_unauthorized()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);

        var status = await GetMyRestaurantsAsync(
            MintToken(ownerId, "RestaurantOwner", "owner.api", OwnerAudience, expired: true));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    private async Task<HttpStatusCode> GetMyRestaurantsAsync(string token)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        using var response = await client.GetAsync("/api/owner/restaurants");
        return response.StatusCode;
    }

    private static string MintToken(int subjectId, string role, string scope, string audience, bool expired = false)
    {
        var expires = expired ? DateTime.UtcNow.AddHours(-1) : DateTime.UtcNow.AddHours(1);
        var notBefore = expires.AddHours(-2);
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, subjectId.ToString()),
                new Claim("role", role),
                new Claim("scope", scope),
            ]),
            NotBefore = notBefore,
            IssuedAt = notBefore,
            Expires = expires,
            Issuer = Issuer,
            Audience = audience,
            SigningCredentials = new SigningCredentials(TestSigningKey, SecurityAlgorithms.HmacSha256)
        };
        return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private string? _connectionString;

        public async Task<int> CreateUserAsync(UserType capabilities)
        {
            _ = Services;
            using var scope = Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            var email = $"{Guid.NewGuid():N}@test.com";
            var user = User.Register(email, email, "Real Token User");
            Assert.True((await users.CreateAsync(user, "Password1!")).Succeeded);
            db.Entry(user).Property(nameof(User.UserType)).CurrentValue = capabilities;
            await db.SaveChangesAsync();
            return user.Id;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                var configuration = services.BuildServiceProvider().GetRequiredService<IConfiguration>();
                _connectionString = new SqlConnectionStringBuilder(configuration.GetConnectionString("TalabatDb"))
                {
                    InitialCatalog = $"TalabatTest_OwnerJWT_{Guid.NewGuid():N}"
                }.ConnectionString;
                services.Remove(services.Single(d => d.ServiceType == typeof(DbContextOptions<TalabatDbContext>)));
                services.AddDbContext<TalabatDbContext>((serviceProvider, options) =>
                {
                    options.UseSqlServer(_connectionString);
                    var interceptor = serviceProvider.GetService<Talabat.Infrastructure.Persistence.Auditing.AuditableEntitySaveChangesInterceptor>();
                    if (interceptor is not null) options.AddInterceptors(interceptor);
                });

                // Keep the host's AddJwtBearer; replace only where the signing key comes from.
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null!;
                    options.MetadataAddress = null!;
                    options.ConfigurationManager = null;
                    options.RequireHttpsMetadata = false;
                    options.TokenValidationParameters.IssuerSigningKey = TestSigningKey;
                });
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
    }
}
