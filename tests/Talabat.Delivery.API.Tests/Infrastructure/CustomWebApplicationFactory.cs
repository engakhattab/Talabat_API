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
using Microsoft.Extensions.Logging;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Delivery.API.Tests.Infrastructure;

public sealed class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private string? _connectionString;

    public int DeliveryAgentUserId { get; private set; }
    public int AgentBUserId { get; private set; }
    public int DeliveryId { get; private set; }

    /// <summary>The order behind <see cref="DeliveryId"/>, assigned to the default test agent.</summary>
    public int OrderId { get; private set; }
    public int PendingDeliveryId { get; private set; }
    public int RoleOnlyAgentUserId { get; private set; }
    public int PendingApplicantUserId { get; private set; }
    public int RejectedApplicantUserId { get; private set; }

    /// <summary>The host's clock. It follows the real time until a test sets it.</summary>
    public TestClock Clock { get; } = new();

    /// <summary>Holds a save at a chosen point. Idle unless a test asks for a hold.</summary>
    public SaveGate SaveGate { get; } = new();

    /// <summary>The sightings of agents that could not be saved.</summary>
    public LostSightings LostSightings { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var sp = services.BuildServiceProvider();
            var config = sp.GetRequiredService<IConfiguration>();
            var originalConnectionString = config.GetConnectionString("TalabatDb");

            var connectionBuilder = new SqlConnectionStringBuilder(originalConnectionString)
            {
                InitialCatalog = $"TalabatTest_Delivery_{Guid.NewGuid():N}"
            };
            _connectionString = connectionBuilder.ConnectionString;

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

                options.AddInterceptors(SaveGate);
            });

            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
            services.AddSingleton<ILoggerProvider>(LostSightings);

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
    }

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

            // Create a DeliveryAgent user
            var agentUser = User.Register("testagent", "agent@test.com", "Test Agent");
            agentUser.InitializeCustomerProfile("Test Agent", 28, null);
            userManager.CreateAsync(agentUser, "Password1!").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(agentUser, "Customer").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(agentUser, "DeliveryAgent").GetAwaiter().GetResult();
            agentUser.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
            agentUser.ApproveDeliveryAgentApplication();
            userManager.UpdateAsync(agentUser).GetAwaiter().GetResult();

            DeliveryAgentUserId = agentUser.Id;

            // Create Agent B (second delivery agent — for ownership tests)
            var agentB = User.Register("testagentb", "agentb@test.com", "Test Agent B");
            userManager.CreateAsync(agentB, "Password1!").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(agentB, "DeliveryAgent").GetAwaiter().GetResult();
            agentB.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
            agentB.ApproveDeliveryAgentApplication();
            userManager.UpdateAsync(agentB).GetAwaiter().GetResult();

            AgentBUserId = agentB.Id;

            // Create a user with DeliveryAgent role but Customer-only UserType (for capability check test)
            var roleOnlyAgent = User.Register("roleonlyagent", "roleonly@test.com", "Role Only Agent");
            userManager.CreateAsync(roleOnlyAgent, "Password1!").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(roleOnlyAgent, "Customer").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(roleOnlyAgent, "DeliveryAgent").GetAwaiter().GetResult();
            // Do NOT call SubmitDeliveryAgentApplication/ApproveDeliveryAgentApplication
            // so UserType remains Customer-only despite having the DeliveryAgent role

            RoleOnlyAgentUserId = roleOnlyAgent.Id;

            var pendingApplicant = User.Register(
                "pendingapplicant",
                "pendingapplicant@test.com",
                "Pending Applicant");
            pendingApplicant.SetPhoneNumber("+201000000001");
            pendingApplicant.SubmitDeliveryAgentApplication(VehicleType.Bike);
            userManager.CreateAsync(pendingApplicant, "Password1!").GetAwaiter().GetResult();
            PendingApplicantUserId = pendingApplicant.Id;

            var rejectedApplicant = User.Register(
                "rejectedapplicant",
                "rejectedapplicant@test.com",
                "Rejected Applicant");
            rejectedApplicant.SubmitDeliveryAgentApplication(VehicleType.Car);
            rejectedApplicant.RejectDeliveryAgentApplication();
            userManager.CreateAsync(rejectedApplicant, "Password1!").GetAwaiter().GetResult();
            RejectedApplicantUserId = rejectedApplicant.Id;

            // Create a customer for the order
            var customer = User.Register("testcustomer", "customer@test.com", "Test Customer");
            customer.SetPhoneNumber("+201000000099");
            userManager.CreateAsync(customer, "Password1!").GetAwaiter().GetResult();
            userManager.AddToRoleAsync(customer, "Customer").GetAwaiter().GetResult();

            // Seed restaurant, product, order, and delivery for ownership tests
            var restaurant = new Restaurant(
                "Ownership Restaurant",
                "Ownership test fixture",
                null,
                new TimeRange(new TimeOnly(8, 0), new TimeOnly(23, 0)),
                new Address("5 Pickup Street", "Cairo", "5", "Ground Floor"));
            db.Restaurants.Add(restaurant);
            db.SaveChanges();

            var product = restaurant.AddProduct(
                "Ownership Item",
                "Ownership test product",
                new Money(10m),
                null);
            db.SaveChanges();

            var order = Order.CreateFromCheckout(
                customer.Id,
                restaurant.Id,
                restaurantName: restaurant.Name,
                [new CheckoutItemSnapshot(product.Id, product.Name, product.CurrentPrice, 1)],
                new DeliveryAddressSnapshot("1 Test Street", "Cairo", "1"),
                DateTime.UtcNow);
            db.Orders.Add(order);
            db.SaveChanges();
            db.OrderFulfillments.Add(AcceptedFulfillment(order));
            OrderId = order.Id;

            var delivery = new Talabat.Domain.Aggregates.DeliveryManagement.Delivery(
                order.Id,
                customer.Id,
                restaurant.Id,
                restaurant.Name,
                new DeliveryAddressSnapshot(
                    restaurant.PickupAddress.Street,
                    restaurant.PickupAddress.City,
                    restaurant.PickupAddress.BuildingNumber,
                    restaurant.PickupAddress.Floor),
                new DeliveryAddressSnapshot("1 Test Street", "Cairo", "1"),
                DateTime.UtcNow);
            delivery.AssignAgent(agentUser.Id, DateTime.UtcNow);
            db.Deliveries.Add(delivery);
            db.SaveChanges();

            DeliveryId = delivery.Id;

            var pendingOrder = Order.CreateFromCheckout(
                customer.Id,
                restaurant.Id,
                restaurantName: restaurant.Name,
                [new CheckoutItemSnapshot(product.Id, product.Name, new Money(product.CurrentPrice.Amount), 1)],
                new DeliveryAddressSnapshot("99 Private Destination", "Giza", "99", "8"),
                DateTime.UtcNow);
            db.Orders.Add(pendingOrder);
            db.SaveChanges();
            db.OrderFulfillments.Add(AcceptedFulfillment(pendingOrder));

            var pendingDelivery = new Talabat.Domain.Aggregates.DeliveryManagement.Delivery(
                pendingOrder.Id,
                customer.Id,
                restaurant.Id,
                restaurant.Name,
                new DeliveryAddressSnapshot(
                    restaurant.PickupAddress.Street,
                    restaurant.PickupAddress.City,
                    restaurant.PickupAddress.BuildingNumber,
                    restaurant.PickupAddress.Floor),
                pendingOrder.DeliveryAddress,
                DateTime.UtcNow);
            db.Deliveries.Add(pendingDelivery);
            db.SaveChanges();

            PendingDeliveryId = pendingDelivery.Id;
        }

        return host;
    }

    /// <summary>A delivery exists only for an accepted order (design D3), so every seeded delivery has one.</summary>
    private static OrderFulfillment AcceptedFulfillment(Order order)
    {
        var placedAt = DateTime.UtcNow;
        var fulfillment = new OrderFulfillment(order.Id, order.RestaurantId, placedAt, TimeSpan.FromMinutes(10));
        fulfillment.Accept(order.RestaurantId, placedAt);
        return fulfillment;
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
            }
        }
        base.Dispose(disposing);
    }
}
