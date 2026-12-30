using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

    private static readonly E2ETestAccounts Accounts = new(Marker, CustomerEmail, AdminEmail, AgentEmail, Password);

    private readonly SqlServerDatabaseFixture _fixture;

    public E2EOrderAdvancerTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Advance_order_command_drives_an_order_to_delivered_and_is_refused_in_production()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);

        // The provisioner creates, then reuses, the test Admin and an approved, online test delivery agent.
        var firstPrepare = await E2ETestHost.PrepareAsync(provider);
        var prepared = await E2ETestHost.PrepareAsync(provider);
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
        await using var production = E2ETestHost.CreateProvider(unreachableConnection, Environments.Production, Accounts);
        var refused = await Assert.ThrowsAsync<E2EProvisioningException>(
            () => AdvanceAsync(production, orderId, E2EAdvanceTarget.Delivered));
        Assert.Equal("unsupported_environment", refused.Code);
    }

    /// <summary>P8-T2: the restaurant steps are recorded with the Admin who took them, so there must be one.</summary>
    [Fact]
    public async Task Advance_order_without_a_test_admin_is_refused()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        var accounts = new E2ETestAccounts(Marker, CustomerEmail, string.Empty, AgentEmail, Password);
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, accounts);
        var prepared = await E2ETestHost.PrepareAsync(provider);
        var orderId = await PlaceOrderAsync(provider, prepared);

        var refused = await Assert.ThrowsAsync<E2EProvisioningException>(
            () => AdvanceAsync(provider, orderId, E2EAdvanceTarget.Accepted));

        Assert.Equal("admin_fixture_missing", refused.Code);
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
}
