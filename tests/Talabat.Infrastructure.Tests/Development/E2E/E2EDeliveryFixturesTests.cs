using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Talabat.Application.Basket.AddItem;
using Talabat.Application.Common.Results;
using Talabat.Application.DeliveryAgents.AssignDelivery;
using Talabat.Application.DeliveryAgents.ProgressArrive;
using Talabat.Application.DeliveryAgents.ProgressPickup;
using Talabat.Application.DeliveryAgents.UpdateLocation;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Application.Ordering.Checkout;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Development.E2E;
using Talabat.Infrastructure.Persistence;
using Talabat.Infrastructure.Tests.Persistence;

namespace Talabat.Infrastructure.Tests.Development.E2E;

/// <summary>
/// <c>prepare-delivery</c> (design 012, Seam 1; issue #50): two named orders for the Delivery E2E suite, created
/// through the real use cases for a dedicated marker-owned fixture Customer.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class E2EDeliveryFixturesTests
{
    private const string Marker = "TALABAT-E2E-P4-DELIVERY";
    private const string CustomerEmail = "e2e.delivery.phase3customer@talabat.test";
    private const string AdminEmail = "e2e.delivery.admin@talabat.test";
    private const string AgentEmail = "e2e.delivery.agent@talabat.test";
    private const string Password = "E2e-Delivery1!";

    private static readonly E2ETestAccounts Accounts = new(Marker, CustomerEmail, AdminEmail, AgentEmail, Password);

    private readonly SqlServerDatabaseFixture _fixture;

    public E2EDeliveryFixturesTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    // 1
    [Fact]
    public async Task Fresh_run_creates_not_ready_and_ready_for_pickup_orders_for_the_fixture_customer()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        var prepared = await E2ETestHost.PrepareAsync(provider);

        var result = await PrepareDeliveryAsync(provider);

        Assert.Equal(1, result.SchemaVersion);
        Assert.Equal("prepare-delivery", result.Operation);
        Assert.False(result.Healed);
        Assert.Equal(prepared.DeliveryAgent!.Id, result.Agent.Id);
        Assert.Equal(AgentEmail, result.Agent.Email);
        Assert.Equal(prepared.Catalog.Restaurant.Id, result.Restaurant.Id);
        Assert.Equal(prepared.Catalog.Restaurant.Name, result.Restaurant.Name);
        Assert.NotEqual(result.Orders.NotReady.OrderId, result.Orders.ReadyForPickup.OrderId);

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var fixtureCustomer = await db.Users.SingleAsync(user => user.Email == E2ETestHost.DeliveryCustomerEmail);
        Assert.True(fixtureCustomer.UserType.HasFlag(UserType.Customer));
        Assert.Null(fixtureCustomer.PasswordHash);

        await AssertFixtureOrderAsync(db, result.Orders.NotReady, fixtureCustomer.Id, OrderFulfillmentStatus.Accepted);
        await AssertFixtureOrderAsync(db, result.Orders.ReadyForPickup, fixtureCustomer.Id, OrderFulfillmentStatus.ReadyForPickup);

        var json = JsonDocument.Parse(E2EProvisioningJson.Serialize(result)).RootElement;
        Assert.Equal(
            ["schemaVersion", "operation", "healed", "agent", "restaurant", "orders"],
            json.EnumerateObject().Select(property => property.Name));
        Assert.Equal(["id", "email"], json.GetProperty("agent").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "name"], json.GetProperty("restaurant").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["notReady", "readyForPickup"], json.GetProperty("orders").EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            ["orderId", "deliveryId"],
            json.GetProperty("orders").GetProperty("notReady").EnumerateObject().Select(p => p.Name));
    }

    // 2
    [Fact]
    public async Task Second_run_on_pristine_fixtures_returns_the_same_ids_and_changes_nothing()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);

        var first = await PrepareDeliveryAsync(provider);
        var ordersBefore = await CountOrdersAsync(provider);

        var second = await PrepareDeliveryAsync(provider);

        Assert.False(second.Healed);
        Assert.Equal(first.Orders, second.Orders);
        Assert.Equal(ordersBefore, await CountOrdersAsync(provider));
    }

    // 3
    [Fact]
    public async Task Pickup_of_the_not_ready_order_is_refused_with_fulfillment_not_ready()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);
        var result = await PrepareDeliveryAsync(provider);
        var deliveryId = result.Orders.NotReady.DeliveryId;

        await ClaimAndArriveAsync(provider, deliveryId, result.Agent.Id);

        await using var scope = provider.CreateAsyncScope();
        var pickup = await scope.ServiceProvider.GetRequiredService<PickUpOrderHandler>()
            .Handle(new PickUpOrderCommand(deliveryId, result.Agent.Id));
        Assert.True(pickup.IsFailure);
        Assert.Equal(ApplicationErrorCodes.FulfillmentNotReady, pickup.Error!.Code);
    }

    // 11 (replaces T2's interim Non_pristine_fixtures_are_refused_as_dirty; rule: spec #49 self-heal decision)
    [Fact]
    public async Task Claimed_fixtures_are_healed_with_new_pristine_orders()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);
        var result = await PrepareDeliveryAsync(provider);

        await using (var scope = provider.CreateAsyncScope())
        {
            var claim = await scope.ServiceProvider.GetRequiredService<AssignDeliveryAgentHandler>()
                .Handle(new AssignDeliveryCommand(result.Orders.ReadyForPickup.DeliveryId, result.Agent.Id));
            Assert.True(claim.IsSuccess);
        }

        var healed = await PrepareDeliveryAsync(provider);

        Assert.True(healed.Healed);
        await AssertPristineAsync(provider, healed);
        Assert.DoesNotContain(healed.Orders.NotReady.OrderId, new[] { result.Orders.NotReady.OrderId, result.Orders.ReadyForPickup.OrderId });
        Assert.DoesNotContain(healed.Orders.ReadyForPickup.OrderId, new[] { result.Orders.NotReady.OrderId, result.Orders.ReadyForPickup.OrderId });
        await AssertDeliveryStatusAsync(provider, result.Orders.NotReady.OrderId, DeliveryStatus.Cancelled);
        await AssertDeliveryStatusAsync(provider, result.Orders.ReadyForPickup.OrderId, DeliveryStatus.Cancelled);
    }

    // 10
    [Fact]
    public async Task Gate_sequence_prepare_mutate_restore_prepare()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);

        var first = await PrepareDeliveryAsync(provider);
        var second = await PrepareDeliveryAsync(provider);
        Assert.Equal(first.Orders, second.Orders);

        var agentId = first.Agent.Id;
        await PickUpAsync(provider, first.Orders.ReadyForPickup.DeliveryId, agentId);
        await using (var scope = provider.CreateAsyncScope())
        {
            var located = await scope.ServiceProvider.GetRequiredService<UpdateLocationHandler>()
                .Handle(new UpdateLocationCommand(agentId, 30.0444m, 31.2357m));
            Assert.True(located.IsSuccess);
        }

        var restored = await RestoreDeliveryAsync(provider);
        Assert.Equal(1, restored.SchemaVersion);
        Assert.Equal("restore-delivery", restored.Operation);
        Assert.Equal(agentId, restored.Agent.Id);

        // Before the Hand-over → Admin cancel; after it → failed by the agent. Nothing is deleted.
        await AssertFulfillmentStatusAsync(provider, first.Orders.NotReady.OrderId, OrderFulfillmentStatus.Cancelled);
        await AssertDeliveryStatusAsync(provider, first.Orders.NotReady.OrderId, DeliveryStatus.Cancelled);
        await AssertFulfillmentStatusAsync(provider, first.Orders.ReadyForPickup.OrderId, OrderFulfillmentStatus.HandedOver);
        await AssertDeliveryStatusAsync(provider, first.Orders.ReadyForPickup.OrderId, DeliveryStatus.Failed);
        await AssertAgentFreeAsync(provider, agentId);
        var ordersAfterRestore = await CountOrdersAsync(provider);
        Assert.Equal(2, ordersAfterRestore);

        var restoredAgain = await RestoreDeliveryAsync(provider);
        Assert.Equal(restored, restoredAgain);
        Assert.Equal(ordersAfterRestore, await CountOrdersAsync(provider));
        await AssertDeliveryStatusAsync(provider, first.Orders.NotReady.OrderId, DeliveryStatus.Cancelled);
        await AssertDeliveryStatusAsync(provider, first.Orders.ReadyForPickup.OrderId, DeliveryStatus.Failed);
        await AssertAgentFreeAsync(provider, agentId);

        var fresh = await PrepareDeliveryAsync(provider);
        Assert.False(fresh.Healed);
        await AssertPristineAsync(provider, fresh);
        Assert.Equal(4, await CountOrdersAsync(provider));
    }

    // 12
    [Fact]
    public async Task An_interrupted_run_is_healed()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        var prepared = await E2ETestHost.PrepareAsync(provider);
        var result = await PrepareDeliveryAsync(provider);

        // Simulate a run interrupted after the first order: only one fixture order is left active.
        await using (var scope = provider.CreateAsyncScope())
        {
            var cancelled = await scope.ServiceProvider.GetRequiredService<CancelFulfillmentHandler>().Handle(
                new CancelFulfillmentCommand(
                    result.Orders.ReadyForPickup.OrderId,
                    new FulfillmentActor.Admin(prepared.Admin!.Id),
                    FulfillmentReasonCode.Other,
                    "simulated interruption"));
            Assert.True(cancelled.IsSuccess);
        }

        var healed = await PrepareDeliveryAsync(provider);

        Assert.True(healed.Healed);
        await AssertPristineAsync(provider, healed);
        await AssertDeliveryStatusAsync(provider, result.Orders.NotReady.OrderId, DeliveryStatus.Cancelled);
    }

    // 13
    [Fact]
    public async Task A_busy_agent_is_healed()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);
        var result = await PrepareDeliveryAsync(provider);
        await PickUpAsync(provider, result.Orders.ReadyForPickup.DeliveryId, result.Agent.Id);

        var healed = await PrepareDeliveryAsync(provider);

        Assert.True(healed.Healed);
        await AssertPristineAsync(provider, healed);
        await AssertDeliveryStatusAsync(provider, result.Orders.ReadyForPickup.OrderId, DeliveryStatus.Failed);
        await AssertAgentFreeAsync(provider, result.Agent.Id);
    }

    // 14
    [Fact]
    public async Task Restore_never_touches_the_phase_3_e2e_customer_orders()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        var prepared = await E2ETestHost.PrepareAsync(provider);
        var phase3OrderId = await PlacePhase3CustomerOrderAsync(provider, prepared);
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IE2EOrderAdvancer>()
                .AdvanceAsync(phase3OrderId, E2EAdvanceTarget.Accepted);
        }

        await PrepareDeliveryAsync(provider);
        await RestoreDeliveryAsync(provider);

        await AssertFulfillmentStatusAsync(provider, phase3OrderId, OrderFulfillmentStatus.Accepted);
        await AssertDeliveryStatusAsync(provider, phase3OrderId, DeliveryStatus.PendingAssignment);
    }

    // 15a
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Restore_refuses_an_unsafe_environment_before_database_access(string environment)
    {
        const string unreachableConnection =
            "Server=127.0.0.1,1;Database=NeverContacted;User Id=none;Password=none;Connect Timeout=1;TrustServerCertificate=True";
        await using var provider = E2ETestHost.CreateProvider(unreachableConnection, environment, Accounts);

        var refused = await Assert.ThrowsAsync<E2EProvisioningException>(() => RestoreDeliveryAsync(provider));

        Assert.Equal("unsupported_environment", refused.Code);
    }

    // 15b
    [Fact]
    public async Task Restore_refuses_a_fixture_customer_that_is_not_marker_owned()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);
        await using (var scope = provider.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var stranger = User.Register(E2ETestHost.DeliveryCustomerEmail, E2ETestHost.DeliveryCustomerEmail, "Real person");
            stranger.InitializeCustomerProfile("Real person", 40, null);
            Assert.True((await userManager.CreateAsync(stranger)).Succeeded);
        }

        var refused = await Assert.ThrowsAsync<E2EProvisioningException>(() => RestoreDeliveryAsync(provider));

        Assert.Equal("delivery_customer_fixture_not_owned", refused.Code);
    }

    // 16
    [Fact]
    public async Task Restore_output_has_the_agent_and_no_orders_credentials_or_pii()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);
        await PrepareDeliveryAsync(provider);

        var json = E2EProvisioningJson.Serialize(await RestoreDeliveryAsync(provider));

        var root = JsonDocument.Parse(json).RootElement;
        Assert.Equal(["schemaVersion", "operation", "agent"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "email"], root.GetProperty("agent").EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain(Password, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Server=", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(E2ETestHost.DeliveryCustomerEmail, json, StringComparison.OrdinalIgnoreCase);
    }

    // 5
    [Fact]
    public async Task Missing_prepare_fixtures_fail_with_a_dedicated_code_and_create_nothing()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);

        var missing = await Assert.ThrowsAsync<E2EProvisioningException>(() => PrepareDeliveryAsync(provider));

        Assert.Equal("delivery_prerequisites_missing", missing.Code);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.False(await db.Users.AnyAsync(user => user.Email == E2ETestHost.DeliveryCustomerEmail));
        Assert.Equal(0, await db.Orders.CountAsync());
    }

    // 6a
    [Theory]
    [InlineData("Production", "unsupported_environment")]
    [InlineData("Staging", "unsupported_environment")]
    public async Task Unsafe_environment_is_refused_before_database_access(string environment, string expectedCode)
    {
        const string unreachableConnection =
            "Server=127.0.0.1,1;Database=NeverContacted;User Id=none;Password=none;Connect Timeout=1;TrustServerCertificate=True";
        await using var provider = E2ETestHost.CreateProvider(unreachableConnection, environment, Accounts);

        var refused = await Assert.ThrowsAsync<E2EProvisioningException>(() => PrepareDeliveryAsync(provider));

        Assert.Equal(expectedCode, refused.Code);
    }

    // 6b
    [Fact]
    public async Task An_existing_fixture_customer_that_is_not_marker_owned_is_refused()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);

        int strangerId;
        await using (var scope = provider.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var stranger = User.Register(E2ETestHost.DeliveryCustomerEmail, E2ETestHost.DeliveryCustomerEmail, "Real person");
            stranger.InitializeCustomerProfile("Real person", 40, null);
            Assert.True((await userManager.CreateAsync(stranger)).Succeeded);
            strangerId = stranger.Id;
        }

        var refused = await Assert.ThrowsAsync<E2EProvisioningException>(() => PrepareDeliveryAsync(provider));

        Assert.Equal("delivery_customer_fixture_not_owned", refused.Code);
        await using var verify = provider.CreateAsyncScope();
        var db = verify.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.Equal(0, await db.Orders.CountAsync(order => order.CustomerId == strangerId));
        Assert.Equal("Real person", (await db.Users.SingleAsync(user => user.Id == strangerId)).FullName);
    }

    // 7
    [Fact]
    public async Task Output_contains_no_credentials_or_fixture_customer_pii()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        await E2ETestHost.PrepareAsync(provider);

        var json = E2EProvisioningJson.Serialize(await PrepareDeliveryAsync(provider));

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var fixtureCustomer = await db.Users.Include("_addresses")
            .SingleAsync(user => user.Email == E2ETestHost.DeliveryCustomerEmail);
        var address = Assert.Single(fixtureCustomer.Addresses);

        Assert.DoesNotContain(Password, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(database.ConnectionString, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Server=", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(E2ETestHost.DeliveryCustomerEmail, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixtureCustomer.FullName, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(address.Details.Street, json, StringComparison.OrdinalIgnoreCase);
    }

    // 8
    [Fact]
    public async Task Orders_of_the_phase_3_e2e_customer_are_untouched()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(database.ConnectionString, Environments.Development, Accounts);
        var prepared = await E2ETestHost.PrepareAsync(provider);
        var phase3OrderId = await PlacePhase3CustomerOrderAsync(provider, prepared);

        var result = await PrepareDeliveryAsync(provider);
        var again = await PrepareDeliveryAsync(provider);

        Assert.DoesNotContain(phase3OrderId, new[] { result.Orders.NotReady.OrderId, result.Orders.ReadyForPickup.OrderId });
        Assert.Equal(result.Orders, again.Orders);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var phase3Fulfillment = await db.OrderFulfillments.SingleAsync(f => f.OrderId == phase3OrderId);
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, phase3Fulfillment.Status);
        Assert.False(await db.Deliveries.AnyAsync(d => d.OrderId == phase3OrderId));
    }

    private static async Task<E2EDeliveryFixturesResult> PrepareDeliveryAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IE2EDeliveryFixtures>().PrepareAsync();
    }

    private static async Task<E2EDeliveryRestoreResult> RestoreDeliveryAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IE2EDeliveryFixtures>().RestoreAsync();
    }

    private static async Task PickUpAsync(ServiceProvider provider, int deliveryId, int agentId)
    {
        await ClaimAndArriveAsync(provider, deliveryId, agentId);
        await using var scope = provider.CreateAsyncScope();
        var pickup = await scope.ServiceProvider.GetRequiredService<PickUpOrderHandler>()
            .Handle(new PickUpOrderCommand(deliveryId, agentId));
        Assert.True(pickup.IsSuccess);
    }

    private static async Task AssertPristineAsync(ServiceProvider provider, E2EDeliveryFixturesResult result)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var fixtureCustomer = await db.Users.SingleAsync(user => user.Email == E2ETestHost.DeliveryCustomerEmail);
        await AssertFixtureOrderAsync(db, result.Orders.NotReady, fixtureCustomer.Id, OrderFulfillmentStatus.Accepted);
        await AssertFixtureOrderAsync(db, result.Orders.ReadyForPickup, fixtureCustomer.Id, OrderFulfillmentStatus.ReadyForPickup);
        var agent = await db.Users.SingleAsync(user => user.Id == result.Agent.Id);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
    }

    private static async Task AssertDeliveryStatusAsync(ServiceProvider provider, int orderId, DeliveryStatus expected)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.Equal(expected, (await db.Deliveries.SingleAsync(d => d.OrderId == orderId)).Status);
    }

    private static async Task AssertFulfillmentStatusAsync(ServiceProvider provider, int orderId, OrderFulfillmentStatus expected)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        Assert.Equal(expected, (await db.OrderFulfillments.SingleAsync(f => f.OrderId == orderId)).Status);
    }

    private static async Task AssertAgentFreeAsync(ServiceProvider provider, int agentId)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var agent = await db.Users.SingleAsync(user => user.Id == agentId);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
        Assert.Null(agent.CurrentLocation);
    }

    private static async Task AssertFixtureOrderAsync(
        TalabatDbContext db,
        E2EDeliveryFixtureOrder fixture,
        int fixtureCustomerId,
        OrderFulfillmentStatus expectedFulfillment)
    {
        var order = await db.Orders.SingleAsync(o => o.Id == fixture.OrderId);
        Assert.Equal(fixtureCustomerId, order.CustomerId);

        var fulfillment = await db.OrderFulfillments.SingleAsync(f => f.OrderId == fixture.OrderId);
        Assert.Equal(expectedFulfillment, fulfillment.Status);

        var delivery = await db.Deliveries.SingleAsync(d => d.OrderId == fixture.OrderId);
        Assert.Equal(fixture.DeliveryId, delivery.Id);
        Assert.Equal(DeliveryStatus.PendingAssignment, delivery.Status);
        Assert.Null(delivery.AssignedAgentId);
    }

    private static async Task<int> CountOrdersAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Orders.CountAsync();
    }

    private static async Task ClaimAndArriveAsync(ServiceProvider provider, int deliveryId, int agentId)
    {
        await using (var scope = provider.CreateAsyncScope())
        {
            var claim = await scope.ServiceProvider.GetRequiredService<AssignDeliveryAgentHandler>()
                .Handle(new AssignDeliveryCommand(deliveryId, agentId));
            Assert.True(claim.IsSuccess);
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var arrive = await scope.ServiceProvider.GetRequiredService<ArrivedAtRestaurantHandler>()
                .Handle(new ArrivedAtRestaurantCommand(deliveryId, agentId));
            Assert.True(arrive.IsSuccess);
        }
    }

    private static async Task<int> PlacePhase3CustomerOrderAsync(ServiceProvider provider, E2EProvisioningResult prepared)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var customer = await db.Users.SingleAsync(user => user.Email == CustomerEmail);

        var added = await scope.ServiceProvider.GetRequiredService<AddCartItemHandler>().Handle(
            new AddCartItemCommand(customer.Id, prepared.Catalog.Restaurant.Id, prepared.Catalog.HappyProduct.Id, 1));
        Assert.True(added.IsSuccess);

        var checkout = await scope.ServiceProvider.GetRequiredService<CheckoutHandler>().Handle(
            new CheckoutCommand(customer.Id, prepared.Addresses.Default.Id));
        Assert.True(checkout.IsSuccess);
        return Assert.IsType<CheckoutSucceededOutcome>(checkout.Value).OrderId;
    }
}
