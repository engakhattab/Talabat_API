using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.Aggregates.Basket;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Customer.API.Tests.Infrastructure;

public sealed class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private string? _connectionString;

    public int ForeignCustomerId { get; private set; }
    public int OwnerCustomerId { get; private set; }
    public int ForeignAddressId { get; private set; }
    public int ForeignOrderId { get; private set; }

    /// <summary>
    /// Creates a fresh persisted user with no customer profile. The default test user
    /// (<see cref="TestAuthHandler.TestUserId"/>) is seeded with a profile, so tests that
    /// exercise the "profile not created" paths must authenticate as one of these instead.
    /// </summary>
    public int CreateUserWithoutProfile()
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var suffix = Guid.NewGuid().ToString("N");
        var user = User.Register($"noprofile-{suffix}", $"noprofile-{suffix}@test.com", "No Profile User");

        var result = userManager.CreateAsync(user, "Password1!").GetAwaiter().GetResult();
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create profile-less test user: {string.Join(", ", result.Errors.Select(e => e.Code))}");
        }

        return user.Id;
    }

    /// <summary>
    /// Creates a fresh Customer with a profile and a default address, so a test can own its cart and orders
    /// without sharing the default test user's seeded cart.
    /// </summary>
    public (int CustomerId, int AddressId) CreateCustomerWithAddress()
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var suffix = Guid.NewGuid().ToString("N");
        var user = User.Register($"customer-{suffix}", $"customer-{suffix}@test.com", "Fresh Customer");
        user.InitializeCustomerProfile("Fresh Customer", 30, null);
        user.AddAddress(new Address("9 Fresh Street", "Cairo", "9"), makeDefault: true);

        var result = userManager.CreateAsync(user, "Password1!").GetAwaiter().GetResult();
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create test customer: {string.Join(", ", result.Errors.Select(e => e.Code))}");
        }

        userManager.AddToRoleAsync(user, "Customer").GetAwaiter().GetResult();
        return (user.Id, user.Addresses.Single().Id);
    }

    /// <summary>Creates an always-open restaurant with one available product and gives the customer a cart with it.</summary>
    public (int RestaurantId, int ProductId) CreateRestaurantAndCart(int customerId, string restaurantName)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();

        var restaurant = new Restaurant(
            restaurantName,
            "Restaurant-name test fixture",
            null,
            new TimeRange(TimeOnly.MinValue, TimeOnly.MaxValue),
            new Address("7 Pickup Street", "Cairo", "7"));
        db.Restaurants.Add(restaurant);
        db.SaveChanges();

        var product = restaurant.AddProduct("Fixture Meal", "Restaurant-name test product", new Money(60m), null);
        db.SaveChanges();

        db.Carts.Add(Cart.Create(
            customerId,
            new CatalogProductSnapshot(product.Id, restaurant.Id, product.Name, product.IsAvailable),
            quantity: 1,
            createdAt: DateTime.UtcNow));
        db.SaveChanges();

        return (restaurant.Id, product.Id);
    }

    /// <summary>Renames a restaurant directly in the catalog (no owner API exists yet).</summary>
    public void RenameRestaurant(int restaurantId, string newName)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = db.Restaurants.Single(item => item.Id == restaurantId);
        restaurant.UpdatePickupDetails(newName, restaurant.PickupAddress);
        db.SaveChanges();
    }

    /// <summary>Pauses a restaurant through its domain transition, as its owner would (spec 013 Q13).</summary>
    public void PauseRestaurant(int restaurantId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        db.Restaurants.Single(item => item.Id == restaurantId).Pause();
        db.SaveChanges();
    }

    /// <summary>Unlists a restaurant (an Admin decision), so customers can no longer order from it.</summary>
    public void UnlistRestaurant(int restaurantId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        db.Restaurants.Single(item => item.Id == restaurantId).Deactivate();
        db.SaveChanges();
    }

    /// <summary>Changes a restaurant's catalog through its domain transitions, as its owner would (spec 013 Q14).</summary>
    public void EditCatalog(int restaurantId, Action<Restaurant> edit)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        edit(db.Restaurants.Include("_products").Single(item => item.Id == restaurantId));
        db.SaveChanges();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var sp = services.BuildServiceProvider();
            var config = sp.GetRequiredService<IConfiguration>();
            var originalConnectionString = config.GetConnectionString("TalabatDb");

            var connectionBuilder = new SqlConnectionStringBuilder(originalConnectionString)
            {
                InitialCatalog = $"TalabatTest_API_{Guid.NewGuid():N}"
            };
            _connectionString = connectionBuilder.ConnectionString;

            // Remove existing DbContextOptions
            var descriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(DbContextOptions<TalabatDbContext>));
            if (descriptor != null)
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<TalabatDbContext>((serviceProvider, options) =>
            {
                options.UseSqlServer(_connectionString);
                var interceptor = serviceProvider.GetService<Talabat.Infrastructure.Persistence.Auditing.AuditableEntitySaveChangesInterceptor>();
                if (interceptor != null)
                {
                    options.AddInterceptors(interceptor);
                }
            });

            services.AddIdentityCore<User>()
                .AddRoles<IdentityRole<int>>()
                .AddEntityFrameworkStores<TalabatDbContext>();

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthHandler.AuthenticationScheme;
                options.DefaultChallengeScheme = TestAuthHandler.AuthenticationScheme;
            })
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                TestAuthHandler.AuthenticationScheme, options => { });
        });

        builder.UseEnvironment("Development");
        builder.UseSetting("PublicOrigin", PublicOrigin);
    }

    /// <summary>The public origin the API composes absolute catalog image URLs from in tests.</summary>
    public const string PublicOrigin = "https://customer.test";

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        using (var scope = host.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<TalabatDbContext>();
            db.Database.Migrate();

            IdentityDataSeeder.SeedRolesAsync(services).GetAwaiter().GetResult();

            var userManager = services.GetRequiredService<UserManager<User>>();
            User testUser;
            if (userManager.Users.All(u => u.Id != TestAuthHandler.TestUserId))
            {
                testUser = User.Register("testuser", "test@test.com", "Test User");
                testUser.InitializeCustomerProfile("Test User", 30, "+201000000001");
                testUser.AddAddress(new Address("1 Checkout Street", "Cairo", "1", "2"), makeDefault: true);
                userManager.CreateAsync(testUser, "Password1!").GetAwaiter().GetResult();
                userManager.AddToRoleAsync(testUser, "Customer").GetAwaiter().GetResult();
            }
            else
            {
                testUser = userManager.Users.Single(u => u.Id == TestAuthHandler.TestUserId);
            }

            var ownerUser = User.Register(
                $"owner-{Guid.NewGuid():N}",
                $"owner-{Guid.NewGuid():N}@test.com",
                "Owner Customer");
            ownerUser.InitializeCustomerProfile("Owner Customer", 30, null);
            ownerUser.AddAddress(new Address("1 Owner Street", "Cairo", "1"), makeDefault: true);
            userManager.CreateAsync(ownerUser, "Password1!").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(ownerUser, "Customer").GetAwaiter().GetResult();


            var foreignUser = User.Register(
                $"foreign-{Guid.NewGuid():N}",
                $"foreign-{Guid.NewGuid():N}@test.com",
                "Foreign Customer");
            foreignUser.InitializeCustomerProfile("Foreign Customer", 31, null);
            foreignUser.AddAddress(new Address("2 Foreign Street", "Giza", "2"), makeDefault: true);
            userManager.CreateAsync(foreignUser, "Password1!").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(foreignUser, "Customer").GetAwaiter().GetResult();

            var restaurant = new Restaurant(
                "Ownership Restaurant",
                "Ownership test fixture",
                null,
                new TimeRange(TimeOnly.MinValue, TimeOnly.MaxValue),
                new Address("5 Pickup Street", "Cairo", "5", "Ground Floor"));
            db.Restaurants.Add(restaurant);
            db.SaveChanges();

            var product = restaurant.AddProduct(
                "Ownership Item",
                "Ownership test product",
                new Money(10m),
                null);
            db.SaveChanges();

            var checkoutCart = Cart.Create(
                testUser.Id,
                new CatalogProductSnapshot(
                    product.Id,
                    restaurant.Id,
                    product.Name,
                    product.IsAvailable),
                quantity: 1,
                createdAt: DateTime.UtcNow);
            db.Carts.Add(checkoutCart);
            db.SaveChanges();

            var foreignOrder = Order.CreateFromCheckout(
                foreignUser.Id,
                restaurant.Id,
                restaurantName: restaurant.Name,
                [new CheckoutItemSnapshot(product.Id, product.Name, product.CurrentPrice, 1)],
                foreignUser.CreateDeliveryAddressSnapshot(foreignUser.Addresses.Single().Id),
                DateTime.UtcNow);
            db.Orders.Add(foreignOrder);
            db.SaveChanges();

            db.OrderFulfillments.Add(new OrderFulfillment(
                foreignOrder.Id,
                restaurant.Id,
                foreignOrder.CreatedAt,
                TimeSpan.FromMinutes(10)));
            db.SaveChanges();

            ForeignCustomerId = foreignUser.Id;
            OwnerCustomerId = ownerUser.Id;
            ForeignAddressId = foreignUser.Addresses.Single().Id;
            ForeignOrderId = foreignOrder.Id;
        }

        return host;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _connectionString != null)
        {
            try
            {
                var builder = new SqlConnectionStringBuilder(_connectionString)
                {
                    InitialCatalog = "master"
                };

                using var connection = new SqlConnection(builder.ConnectionString);
                connection.Open();

                using var command = connection.CreateCommand();
                var dbName = new SqlConnectionStringBuilder(_connectionString).InitialCatalog;
                command.CommandText = $@"
                    IF DB_ID(N'{dbName}') IS NOT NULL
                    BEGIN
                        ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        DROP DATABASE [{dbName}];
                    END";
                command.ExecuteNonQuery();
            }
            catch
            {
                // Suppress disposal errors to not crash test run
            }
        }
        base.Dispose(disposing);
    }
}
