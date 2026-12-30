using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Talabat.Application.Common.Results;
using Talabat.Application.DeliveryAgents.AssignDelivery;
using Talabat.Application.DeliveryAgents.ProgressArrive;
using Talabat.Application.DeliveryAgents.ProgressDeliver;
using Talabat.Application.DeliveryAgents.ProgressOutForDelivery;
using Talabat.Application.DeliveryAgents.ProgressPickup;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.AcceptOrder;
using Talabat.Application.Fulfillment.MarkReady;
using Talabat.Application.Fulfillment.StartPreparing;
using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.Interfaces;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Infrastructure.Development.E2E;

/// <summary>
/// <c>advance-order</c> (design D14): moves an order forward one lifecycle step at a time by running the same
/// Application use cases the role APIs run — restaurant steps as the test Admin acting on the restaurant's behalf,
/// delivery steps as the test delivery agent. It never writes a state directly, so every business rule still applies.
/// </summary>
public sealed class E2EOrderAdvancer : IE2EOrderAdvancer
{
    private const int MaxSteps = 12;

    private readonly IServiceProvider _services;
    private readonly IOrderFulfillmentRepository _fulfillments;
    private readonly IDeliveryRepository _deliveries;
    private readonly TalabatDbContext _dbContext;
    private readonly UserManager<User> _userManager;
    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly E2EProvisioningOptions _options;

    public E2EOrderAdvancer(
        IServiceProvider services,
        IOrderFulfillmentRepository fulfillments,
        IDeliveryRepository deliveries,
        TalabatDbContext dbContext,
        UserManager<User> userManager,
        IHostEnvironment environment,
        IConfiguration configuration,
        IOptions<E2EProvisioningOptions> options)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _fulfillments = fulfillments ?? throw new ArgumentNullException(nameof(fulfillments));
        _deliveries = deliveries ?? throw new ArgumentNullException(nameof(deliveries));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<E2EOrderAdvanceResult> AdvanceAsync(
        int orderId,
        E2EAdvanceTarget target,
        CancellationToken cancellationToken = default)
    {
        E2EEnvironmentGuard.EnsureAllowed(_environment, _options);

        if (!Enum.IsDefined(target))
        {
            throw new E2EProvisioningException("invalid_target", "The requested target state is not supported.");
        }

        var targetStage = StageOf(target);

        for (var step = 0; step <= MaxSteps; step++)
        {
            var (fulfillment, delivery) = await LoadAsync(orderId, cancellationToken);
            var stage = CurrentStage(fulfillment, delivery);

            if (stage == targetStage)
            {
                return Result(orderId, target, fulfillment, delivery);
            }

            if (stage > targetStage)
            {
                throw new E2EProvisioningException(
                    "order_past_target",
                    $"Order {orderId} is already past {target}; orders only move forward.");
            }

            await RunNextStepAsync(orderId, stage, delivery, cancellationToken);
        }

        throw new E2EProvisioningException(
            "advance_did_not_converge",
            $"Order {orderId} did not reach {target}.");
    }

    private async Task<(OrderFulfillment Fulfillment, Delivery? Delivery)> LoadAsync(
        int orderId,
        CancellationToken cancellationToken)
    {
        var fulfillment = await _fulfillments.GetByOrderIdAsync(orderId, cancellationToken)
            ?? throw new E2EProvisioningException("order_not_found", $"Order {orderId} was not found.");
        var delivery = await _deliveries.GetByOrderIdAsync(orderId, cancellationToken);
        return (fulfillment, delivery);
    }

    /// <summary>0 Placed, 1 Accepted, 2 Preparing, 3 ReadyForPickup, 4 PickedUp, 5 OutForDelivery, 6 Delivered.</summary>
    private static int CurrentStage(OrderFulfillment fulfillment, Delivery? delivery)
    {
        return (fulfillment.Status, delivery?.Status) switch
        {
            (_, DeliveryStatus.Failed or DeliveryStatus.Cancelled) => Terminal(fulfillment.OrderId),
            (OrderFulfillmentStatus.AwaitingRestaurant, _) => 0,
            (OrderFulfillmentStatus.Accepted, _) => 1,
            (OrderFulfillmentStatus.Preparing, _) => 2,
            (OrderFulfillmentStatus.ReadyForPickup, _) => 3,
            (OrderFulfillmentStatus.HandedOver, DeliveryStatus.PickedUp) => 4,
            (OrderFulfillmentStatus.HandedOver, DeliveryStatus.OutForDelivery) => 5,
            (OrderFulfillmentStatus.HandedOver, DeliveryStatus.Delivered) => 6,
            _ => Terminal(fulfillment.OrderId)
        };
    }

    private static int StageOf(E2EAdvanceTarget target) => (int)target + 1;

    private static int Terminal(int orderId)
    {
        throw new E2EProvisioningException(
            "order_terminal",
            $"Order {orderId} has ended (rejected, cancelled or failed) and cannot be advanced.");
    }

    private async Task RunNextStepAsync(
        int orderId,
        int stage,
        Delivery? delivery,
        CancellationToken cancellationToken)
    {
        // The restaurant steps run as the test Admin, who is recorded as having taken them.
        switch (stage)
        {
            case 0:
                Ensure("accept", await Handler<AcceptOrderHandler>()
                    .Handle(new AcceptOrderCommand(orderId, await AdminAsync(cancellationToken)), cancellationToken));
                return;
            case 1:
                Ensure("start-preparing", await Handler<StartPreparingHandler>()
                    .Handle(new StartPreparingCommand(orderId, await AdminAsync(cancellationToken)), cancellationToken));
                return;
            case 2:
                Ensure("mark-ready", await Handler<MarkReadyHandler>()
                    .Handle(new MarkReadyCommand(orderId, await AdminAsync(cancellationToken)), cancellationToken));
                return;
        }

        // Delivery steps (stage 3 onwards) run as the test delivery agent.
        var agentId = await AgentIdAsync(cancellationToken);
        if (delivery is null)
        {
            throw new E2EProvisioningException(
                "unexpected_order_state",
                $"Order {orderId} has no delivery although the restaurant accepted it.");
        }

        var deliveryId = delivery.Id;

        switch (stage, delivery.Status)
        {
            case (3, DeliveryStatus.PendingAssignment):
                Ensure("claim", await Handler<AssignDeliveryAgentHandler>()
                    .Handle(new AssignDeliveryCommand(deliveryId, agentId), cancellationToken));
                return;
            case (3, DeliveryStatus.Assigned):
                Ensure("arrive", await Handler<ArrivedAtRestaurantHandler>()
                    .Handle(new ArrivedAtRestaurantCommand(deliveryId, agentId), cancellationToken));
                return;
            case (3, DeliveryStatus.ArrivedAtRestaurant):
                Ensure("pickup", await Handler<PickUpOrderHandler>()
                    .Handle(new PickUpOrderCommand(deliveryId, agentId), cancellationToken));
                return;
            case (4, _):
                Ensure("out-for-delivery", await Handler<OutForDeliveryHandler>()
                    .Handle(new OutForDeliveryCommand(deliveryId, agentId), cancellationToken));
                return;
            case (5, _):
                Ensure("deliver", await Handler<DeliverOrderHandler>()
                    .Handle(new DeliverOrderCommand(deliveryId, agentId), cancellationToken));
                return;
            default:
                throw new E2EProvisioningException(
                    "unexpected_order_state",
                    $"Order {orderId} is in a state advance-order cannot move forward.");
        }
    }

    private async Task<FulfillmentActor.Admin> AdminAsync(CancellationToken cancellationToken)
    {
        var staff = await new E2EStaffFixtures(_dbContext, _userManager, _configuration, _options)
            .FindAsync(cancellationToken);

        return staff.Admin is { } admin
            ? new FulfillmentActor.Admin(admin.Id)
            : throw new E2EProvisioningException(
                "admin_fixture_missing",
                "Run the prepare operation (with E2E:Provisioning:AdminEmail set) before advancing an order.");
    }

    private async Task<int> AgentIdAsync(CancellationToken cancellationToken)
    {
        var staff = await new E2EStaffFixtures(_dbContext, _userManager, _configuration, _options)
            .FindAsync(cancellationToken);

        return staff.Agent?.Id ?? throw new E2EProvisioningException(
            "agent_fixture_missing",
            "Run the prepare operation (with E2E:Provisioning:DeliveryAgentEmail set) before advancing past ReadyForPickup.");
    }

    private T Handler<T>() where T : notnull => _services.GetRequiredService<T>();

    private static void Ensure<T>(string step, UseCaseResult<T> result)
    {
        if (result.IsFailure)
        {
            throw new E2EProvisioningException(
                "step_refused",
                $"The {step} step was refused [{result.Error!.Code}]: {result.Error.Message}");
        }
    }

    private E2EOrderAdvanceResult Result(
        int orderId,
        E2EAdvanceTarget target,
        OrderFulfillment fulfillment,
        Delivery? delivery)
    {
        return new E2EOrderAdvanceResult(
            Version: 1,
            Operation: "advance-order",
            Environment: _environment.EnvironmentName,
            OrderId: orderId,
            Target: target.ToString(),
            Status: CustomerOrderStatusMapper.Map(fulfillment, delivery).Status.ToString(),
            DeliveryStatus: delivery?.Status.ToString());
    }
}
