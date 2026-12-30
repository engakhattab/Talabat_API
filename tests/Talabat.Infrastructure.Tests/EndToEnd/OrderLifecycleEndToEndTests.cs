using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Talabat.Application.Basket.AddItem;
using Talabat.Application.Common.Results;
using Talabat.Application.DeliveryAgents.AssignDelivery;
using Talabat.Application.DeliveryAgents.GetPendingDeliveries;
using Talabat.Application.DeliveryAgents.ProgressArrive;
using Talabat.Application.DeliveryAgents.ProgressDeliver;
using Talabat.Application.DeliveryAgents.ProgressOutForDelivery;
using Talabat.Application.DeliveryAgents.ProgressPickup;
using Talabat.Application.DeliveryAgents.ProgressRelease;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.AcceptOrder;
using Talabat.Application.Fulfillment.MarkReady;
using Talabat.Application.Fulfillment.StartPreparing;
using Talabat.Application.Ordering.Checkout;
using Talabat.Application.Ordering.GetOrderDetails;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Development.E2E;
using Talabat.Infrastructure.Persistence;
using Talabat.Infrastructure.Tests.Development.E2E;
using Talabat.Infrastructure.Tests.Persistence;

namespace Talabat.Infrastructure.Tests.EndToEnd;

/// <summary>
/// Design §4 tests 35 and 36: the whole order lifecycle on a real SQL Server database, driven through the same
/// Application use cases the Customer, Admin and Delivery hosts call. Each step runs in its own DI scope, like one
/// HTTP request, so every read comes back from the database rather than from a tracked entity.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class OrderLifecycleEndToEndTests
{
    private const string Password = "E2e-Lifecycle1!";
    private const string SecondAgentEmail = "e2e.lifecycle.agent2@talabat.test";

    private static readonly E2ETestAccounts Accounts = new(
        "TALABAT-E2E-T9-LIFECYCLE",
        "e2e.lifecycle.customer@talabat.test",
        "e2e.lifecycle.admin@talabat.test",
        "e2e.lifecycle.agent@talabat.test",
        Password);

    private readonly SqlServerDatabaseFixture _fixture;

    public OrderLifecycleEndToEndTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Customer_order_accepted_prepared_picked_up_and_delivered_is_visible_to_customer_at_every_step()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(
            database.ConnectionString, Environments.Development, Accounts);
        var prepared = await E2ETestHost.PrepareAsync(provider);
        var agentId = prepared.DeliveryAgent!.Id;
        var (customerId, orderId) = await PlaceOrderAsync(provider, prepared);

        // Placed: the restaurant has not decided, so no delivery exists and agents cannot see the order (D3).
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Placed, agentAssigned: false);
        Assert.Null(await FindPendingDeliveryAsync(provider, agentId, orderId));

        Succeeded(await Step(provider, s => s.GetRequiredService<AcceptOrderHandler>()
            .Handle(new AcceptOrderCommand(orderId, new FulfillmentActor.Admin(prepared.Admin!.Id)))));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Accepted, agentAssigned: false);

        // Dispatch during preparation (D4): the agent claims while the kitchen has only accepted.
        var deliveryId = (await FindPendingDeliveryAsync(provider, agentId, orderId))!.Id;
        Succeeded(await Step(provider, s => s.GetRequiredService<AssignDeliveryAgentHandler>()
            .Handle(new AssignDeliveryCommand(deliveryId, agentId))));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Accepted, agentAssigned: true);

        Succeeded(await Step(provider, s => s.GetRequiredService<StartPreparingHandler>()
            .Handle(new StartPreparingCommand(orderId, new FulfillmentActor.Admin(prepared.Admin!.Id)))));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Preparing, agentAssigned: true);

        // The agent may arrive before the food is ready, but cannot pick it up yet (D5, BR-DEL-019).
        Succeeded(await Step(provider, s => s.GetRequiredService<ArrivedAtRestaurantHandler>()
            .Handle(new ArrivedAtRestaurantCommand(deliveryId, agentId))));
        var tooEarly = await Step(provider, s => s.GetRequiredService<PickUpOrderHandler>()
            .Handle(new PickUpOrderCommand(deliveryId, agentId)));
        Assert.False(tooEarly.IsSuccess);
        Assert.Equal(ApplicationErrorCodes.FulfillmentNotReady, tooEarly.Error!.Code);
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Preparing, agentAssigned: true);

        Succeeded(await Step(provider, s => s.GetRequiredService<MarkReadyHandler>()
            .Handle(new MarkReadyCommand(orderId, new FulfillmentActor.Admin(prepared.Admin!.Id)))));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.ReadyForPickup, agentAssigned: true);

        Succeeded(await Step(provider, s => s.GetRequiredService<PickUpOrderHandler>()
            .Handle(new PickUpOrderCommand(deliveryId, agentId))));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.OnTheWay, agentAssigned: true);

        Succeeded(await Step(provider, s => s.GetRequiredService<OutForDeliveryHandler>()
            .Handle(new OutForDeliveryCommand(deliveryId, agentId))));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.OnTheWay, agentAssigned: true);

        Succeeded(await Step(provider, s => s.GetRequiredService<DeliverOrderHandler>()
            .Handle(new DeliverOrderCommand(deliveryId, agentId))));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Delivered, agentAssigned: true);

        Assert.Equal(DeliveryAgentStatus.Available, await AgentStatusAsync(provider, agentId));
    }

    [Fact]
    public async Task Agent_release_returns_order_to_queue_and_second_agent_completes_it()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = E2ETestHost.CreateProvider(
            database.ConnectionString, Environments.Development, Accounts);
        var prepared = await E2ETestHost.PrepareAsync(provider);
        var firstAgentId = prepared.DeliveryAgent!.Id;
        var secondAgentId = await CreateOnlineAgentAsync(provider, SecondAgentEmail);
        var (customerId, orderId) = await PlaceOrderAsync(provider, prepared);

        Succeeded(await Step(provider, s => s.GetRequiredService<AcceptOrderHandler>()
            .Handle(new AcceptOrderCommand(orderId, new FulfillmentActor.Admin(prepared.Admin!.Id)))));
        var deliveryId = (await FindPendingDeliveryAsync(provider, firstAgentId, orderId))!.Id;
        Succeeded(await Step(provider, s => s.GetRequiredService<AssignDeliveryAgentHandler>()
            .Handle(new AssignDeliveryCommand(deliveryId, firstAgentId))));
        Succeeded(await Step(provider, s => s.GetRequiredService<ArrivedAtRestaurantHandler>()
            .Handle(new ArrivedAtRestaurantCommand(deliveryId, firstAgentId))));

        // While the first agent holds it, the second agent cannot see it.
        Assert.Null(await FindPendingDeliveryAsync(provider, secondAgentId, orderId));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Accepted, agentAssigned: true);

        // Release (D6, BR-DEL-017): same delivery row back in the queue, first agent free, the kitchen untouched.
        var released = Succeeded(await Step(provider, s => s.GetRequiredService<ReleaseDeliveryHandler>()
            .Handle(new ReleaseDeliveryCommand.ByAgent(deliveryId, firstAgentId))));
        Assert.Equal(firstAgentId, released.ReleasedAgentId);
        Assert.Equal(DeliveryAgentStatus.Available, await AgentStatusAsync(provider, firstAgentId));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Accepted, agentAssigned: false);

        var requeued = await FindPendingDeliveryAsync(provider, secondAgentId, orderId);
        Assert.NotNull(requeued);
        Assert.Equal(deliveryId, requeued.Id);
        Assert.Equal(DeliveryStatus.PendingAssignment, requeued.Status);

        // The released agent can no longer act on it.
        var stale = await Step(provider, s => s.GetRequiredService<PickUpOrderHandler>()
            .Handle(new PickUpOrderCommand(deliveryId, firstAgentId)));
        Assert.False(stale.IsSuccess);

        // A second agent completes the order.
        Succeeded(await Step(provider, s => s.GetRequiredService<AssignDeliveryAgentHandler>()
            .Handle(new AssignDeliveryCommand(deliveryId, secondAgentId))));
        Assert.Equal(DeliveryAgentStatus.Busy, await AgentStatusAsync(provider, secondAgentId));
        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Accepted, agentAssigned: true);

        Succeeded(await Step(provider, s => s.GetRequiredService<MarkReadyHandler>()
            .Handle(new MarkReadyCommand(orderId, new FulfillmentActor.Admin(prepared.Admin!.Id)))));
        Succeeded(await Step(provider, s => s.GetRequiredService<ArrivedAtRestaurantHandler>()
            .Handle(new ArrivedAtRestaurantCommand(deliveryId, secondAgentId))));
        Succeeded(await Step(provider, s => s.GetRequiredService<PickUpOrderHandler>()
            .Handle(new PickUpOrderCommand(deliveryId, secondAgentId))));
        Succeeded(await Step(provider, s => s.GetRequiredService<OutForDeliveryHandler>()
            .Handle(new OutForDeliveryCommand(deliveryId, secondAgentId))));
        Succeeded(await Step(provider, s => s.GetRequiredService<DeliverOrderHandler>()
            .Handle(new DeliverOrderCommand(deliveryId, secondAgentId))));

        await AssertCustomerSeesAsync(
            provider, customerId, orderId, CustomerOrderStatus.Delivered, agentAssigned: true);
        Assert.Equal(DeliveryAgentStatus.Available, await AgentStatusAsync(provider, firstAgentId));
        Assert.Equal(DeliveryAgentStatus.Available, await AgentStatusAsync(provider, secondAgentId));

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var delivery = await db.Set<Delivery>().AsNoTracking().SingleAsync(d => d.OrderId == orderId);
        Assert.Equal(secondAgentId, delivery.AssignedAgentId);
    }

    private static async Task AssertCustomerSeesAsync(
        ServiceProvider provider,
        int customerId,
        int orderId,
        CustomerOrderStatus expectedStatus,
        bool agentAssigned)
    {
        await using var scope = provider.CreateAsyncScope();
        var details = await scope.ServiceProvider
            .GetRequiredService<GetOrderDetailsHandler>()
            .Handle(new GetOrderDetailsQuery(customerId, orderId));

        Assert.True(details.IsSuccess, details.Error?.Message);
        Assert.Equal(expectedStatus, details.Value!.Status);
        Assert.Equal(agentAssigned, details.Value.DeliveryAgentAssigned);
    }

    private static async Task<PendingDeliveryDto?> FindPendingDeliveryAsync(
        ServiceProvider provider,
        int agentId,
        int orderId)
    {
        await using var scope = provider.CreateAsyncScope();
        var pending = Succeeded(await scope.ServiceProvider
            .GetRequiredService<GetPendingDeliveriesHandler>()
            .Handle(new GetPendingDeliveriesQuery(agentId)));
        return pending.SingleOrDefault(delivery => delivery.OrderId == orderId);
    }

    // One use case in its own scope, like one HTTP request.
    private static async Task<UseCaseResult<T>> Step<T>(
        ServiceProvider provider,
        Func<IServiceProvider, Task<UseCaseResult<T>>> useCase)
    {
        await using var scope = provider.CreateAsyncScope();
        return await useCase(scope.ServiceProvider);
    }

    private static T Succeeded<T>(UseCaseResult<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value!;
    }

    private static async Task<(int CustomerId, int OrderId)> PlaceOrderAsync(
        ServiceProvider provider,
        E2EProvisioningResult prepared)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var customer = await db.Users.SingleAsync(user => user.Email == Accounts.CustomerEmail);

        var added = await scope.ServiceProvider.GetRequiredService<AddCartItemHandler>().Handle(
            new AddCartItemCommand(customer.Id, prepared.Catalog.Restaurant.Id, prepared.Catalog.HappyProduct.Id, 1));
        Assert.True(added.IsSuccess);

        var checkout = await scope.ServiceProvider.GetRequiredService<CheckoutHandler>().Handle(
            new CheckoutCommand(customer.Id, prepared.Addresses.Default.Id));
        Assert.True(checkout.IsSuccess);
        return (customer.Id, Assert.IsType<CheckoutSucceededOutcome>(checkout.Value).OrderId);
    }

    private static async Task<int> CreateOnlineAgentAsync(ServiceProvider provider, string email)
    {
        await using var scope = provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();

        var agent = User.Register(email, email, "Second E2E Agent");
        Assert.True((await userManager.CreateAsync(agent, Password)).Succeeded);
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        await db.SaveChangesAsync();
        return agent.Id;
    }

    private static async Task<DeliveryAgentStatus?> AgentStatusAsync(ServiceProvider provider, int agentId)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return (await db.Users.AsNoTracking().SingleAsync(user => user.Id == agentId)).DeliveryAgentStatus;
    }
}
