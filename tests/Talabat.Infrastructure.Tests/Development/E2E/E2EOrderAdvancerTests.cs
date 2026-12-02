using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Talabat.Application;
using Talabat.Application.Basket.AddItem;
using Talabat.Application.Ordering.Checkout;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Development.E2E;
using Talabat.Infrastructure.Persistence;
using Talabat.Infrastructure.Tests.Persistence;

namespace Talabat.Infrastructure.Tests.Development.E2E;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class E2EOrderAdvancerTests
{
    private const string Marker = "TALABAT-E2E-T8-ADVANCE";
    private const string CustomerEmail = "e2e.advance.customer@talabat.test";
    private const string AdminEmail = "e2e.advance.admin@talabat.test";
    private const string AgentEmail = "e2e.advance.agent@talabat.test";
    private const string Password = "E2e-Advance1!";

    private readonly SqlServerDatabaseFixture _fixture;

    public E2EOrderAdvancerTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Advance_order_command_drives_an_order_to_delivered_and_is_refused_in_production()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = CreateProvider(database.ConnectionString, Environments.Development);

        // The provisioner creates, then reuses, the test Admin and an approved, online test delivery agent.
        var firstPrepare = await PrepareAsync(provider);
        var prepared = await PrepareAsync(provider);
        Assert.Equal(firstPrepare.Admin!.Id, prepared.Admin!.Id);
        Assert.Equal(firstPrepare.DeliveryAgent!.Id, prepared.DeliveryAgent!.Id);
        Assert.Equal(AdminEmail, prepared.Admin.Email);
        Assert.Equal(AgentEmail, prepared.DeliveryAgent.Email);
        await AssertStaffFixturesAsync(provider, prepared);

        var orderId = await PlaceOrderAsync(provider, prepared);

        // Each target is reached through the real use cases; repeating a reached target is a no-op.
        var accepted = await AdvanceAsync(provider, orderId, E2EAdvanceTarget.Accepted);
        Assert.Equal("Accepted", accepted.Status);
        Assert.Equal("advance-order", accepted.Operation);
        Assert.Equal(orderId, accepted.OrderId);

        var acceptedAgain = await AdvanceAsync(provider, orderId, E2EAdvanceTarget.Accepted);
        Assert.Equal("Accepted", acceptedAgain.Status);

        var ready = await AdvanceAsync(provider, orderId, E2EAdvanceTarget.ReadyForPickup);
        Assert.Equal("ReadyForPickup", ready.Status);

        var pickedUp = await AdvanceAsync(provider, orderId, E2EAdvanceTarget.PickedUp);
        Assert.Equal("OnTheWay", pickedUp.Status);
        Assert.Equal("PickedUp", pickedUp.DeliveryStatus);

        var delivered = await AdvanceAsync(provider, orderId, E2EAdvanceTarget.Delivered);
        Assert.Equal("Delivered", delivered.Status);
        Assert.Equal("Delivered", delivered.DeliveryStatus);

        // An order cannot be moved backwards.
        var backwards = await Assert.ThrowsAsync<E2EProvisioningException>(
            () => AdvanceAsync(provider, orderId, E2EAdvanceTarget.Preparing));
        Assert.Equal("order_past_target", backwards.Code);

        // The test agent is free again after delivering.
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            var agent = await db.Users.SingleAsync(user => user.Id == prepared.DeliveryAgent.Id);
            Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
        }

        var missing = await Assert.ThrowsAsync<E2EProvisioningException>(
            () => AdvanceAsync(provider, orderId + 1000, E2EAdvanceTarget.Accepted));
        Assert.Equal("order_not_found", missing.Code);

        // Refused in Production before touching the database.
        const string unreachableConnection =
            "Server=127.0.0.1,1;Database=NeverContacted;User Id=none;Password=none;Connect Timeout=1;TrustServerCertificate=True";
        await using var production = CreateProvider(unreachableConnection, Environments.Production);
        var refused = await Assert.ThrowsAsync<E2EProvisioningException>(
            () => AdvanceAsync(production, orderId, E2EAdvanceTarget.Delivered));
        Assert.Equal("unsupported_environment", refused.Code);
    }

    private static async Task AssertStaffFixturesAsync(ServiceProvider provider, E2EProvisioningResult prepared)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();

        var admin = await db.Users.SingleAsync(user => user.Id == prepared.Admin!.Id);
        Assert.True(admin.UserType.HasFlag(UserType.Admin));
        Assert.True(await userManager.IsInRoleAsync(admin, "Admin"));
        Assert.True(await userManager.CheckPasswordAsync(admin, Password));

        var agent = await db.Users.SingleAsync(user => user.Id == prepared.DeliveryAgent!.Id);
        Assert.True(agent.UserType.HasFlag(UserType.DeliveryAgent));
        Assert.Equal(AgentApprovalStatus.Approved, agent.AgentApprovalStatus);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
        Assert.True(await userManager.IsInRoleAsync(agent, "DeliveryAgent"));
        Assert.True(await userManager.CheckPasswordAsync(agent, Password));
    }

    private static async Task<int> PlaceOrderAsync(ServiceProvider provider, E2EProvisioningResult prepared)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var customer = await db.Users.SingleAsync(user => user.Email == CustomerEmail);

        var added = await scope.ServiceProvider.GetRequiredService<AddCartItemHandler>().Handle(
            new AddCartItemCommand(
                customer.Id,
                prepared.Catalog.Restaurant.Id,
                prepared.Catalog.HappyProduct.Id,
                1));
        Assert.True(added.IsSuccess);

        var checkout = await scope.ServiceProvider.GetRequiredService<CheckoutHandler>().Handle(
            new CheckoutCommand(customer.Id, prepared.Addresses.Default.Id));
        Assert.True(checkout.IsSuccess);
        return Assert.IsType<CheckoutSucceededOutcome>(checkout.Value).OrderId;
    }

    private static async Task<E2EProvisioningResult> PrepareAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider
            .GetRequiredService<IE2EProvisioner>()
            .ExecuteAsync(E2EProvisioningOperation.Prepare);
    }

    private static async Task<E2EOrderAdvanceResult> AdvanceAsync(
        ServiceProvider provider,
        int orderId,
        E2EAdvanceTarget target)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider
            .GetRequiredService<IE2EOrderAdvancer>()
            .AdvanceAsync(orderId, target);
    }

    private static ServiceProvider CreateProvider(string connectionString, string environment)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:TalabatDb"] = connectionString,
                ["E2E_CUSTOMER_EMAIL"] = CustomerEmail,
                ["E2E_CUSTOMER_PASSWORD"] = Password,
                ["E2E_ADMIN_PASSWORD"] = Password,
                ["E2E_AGENT_PASSWORD"] = Password,
                ["E2E:Provisioning:Enabled"] = "true",
                ["E2E:Provisioning:Marker"] = Marker,
                ["E2E:Provisioning:CustomerEmailMarker"] = "e2e",
                ["E2E:Provisioning:DisplayName"] = $"Talabat E2E Test Customer [{Marker}]",
                ["E2E:Provisioning:Age"] = "30",
                ["E2E:Provisioning:AdminEmail"] = AdminEmail,
                ["E2E:Provisioning:DeliveryAgentEmail"] = AgentEmail,
                ["E2E:Provisioning:DefaultAddress:Label"] = $"E2E Default Address [{Marker}]",
                ["E2E:Provisioning:DefaultAddress:City"] = "Cairo",
                ["E2E:Provisioning:DefaultAddress:BuildingNumber"] = "TEST-A",
                ["E2E:Provisioning:AlternateAddress:Label"] = $"E2E Alternate Address [{Marker}]",
                ["E2E:Provisioning:AlternateAddress:City"] = "Giza",
                ["E2E:Provisioning:AlternateAddress:BuildingNumber"] = "TEST-B",
                ["E2E:Provisioning:Catalog:RestaurantName"] = $"Talabat E2E Restaurant [{Marker}]",
                ["E2E:Provisioning:Catalog:HappyProductName"] = $"E2E Happy Product [{Marker}]",
                ["E2E:Provisioning:Catalog:HappyProductPrice"] = "125.00",
                ["E2E:Provisioning:Catalog:NegativeProductName"] = $"E2E Negative Product [{Marker}]",
                ["E2E:Provisioning:Catalog:NegativeProductPrice"] = "95.00"
            })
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
