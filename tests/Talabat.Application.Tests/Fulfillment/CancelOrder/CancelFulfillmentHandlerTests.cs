using Talabat.Application.Common.Results;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Application.Tests.TestDoubles;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Tests.Fulfillment.CancelOrder;

/// <summary>Restaurant and Admin cancellation (design D7, D12, D13; §4 tests 22–24).</summary>
public sealed class CancelFulfillmentHandlerTests
{
    private const int OrderId = 1;
    private const int RestaurantId = 1;
    private const int AgentId = 42;
    private static readonly DateTime CancelledAt = TestData.UtcNow.AddMinutes(10);

    private readonly FakeOrderRepository _orders = new();
    private readonly FakeOrderFulfillmentRepository _fulfillments = new();
    private readonly FakeDeliveryRepository _deliveries = new();
    private readonly FakeUserRepository _users = new();
    private readonly FakeUnitOfWork _unitOfWork;
    private readonly OrderFulfillment _fulfillment;

    public CancelFulfillmentHandlerTests()
    {
        _unitOfWork = new FakeUnitOfWork(_orders, _fulfillments, _deliveries, _users);

        var order = TestData.CreateOrder(id: OrderId, customerId: 9, restaurantId: RestaurantId);
        _orders.Orders.Add(order);
        _fulfillment = TestData.CreateFulfillment(order);
        _fulfillments.Fulfillments.Add(_fulfillment);
    }

    // Design §4 test 22 (D7, Q2, Q20).
    [Fact]
    public async Task Restaurant_cancel_after_accept_cancels_delivery_and_releases_agent()
    {
        var (delivery, agent) = AcceptedWithAssignedAgent();

        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            OrderId, new FulfillmentActor.Restaurant(RestaurantId), FulfillmentReasonCode.KitchenIssue, "Fryer broke"));

        Assert.True(result.IsSuccess);
        Assert.Equal(
            new CancelledFulfillment(OrderId, CancellationActor.Restaurant, FulfillmentReasonCode.KitchenIssue, CancelledAt),
            result.Value);
        Assert.Equal(OrderFulfillmentStatus.Cancelled, _fulfillment.Status);
        Assert.Equal(CancellationActor.Restaurant, _fulfillment.CancelledBy);
        Assert.Equal(DeliveryStatus.Cancelled, delivery.Status);
        Assert.Equal(AgentId, delivery.AssignedAgentId);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
        Assert.Equal(1, _unitOfWork.TransactionCount);
        Assert.Equal(1, _unitOfWork.SaveChangesInsideTransactionCount);
        Assert.Equal(1, _unitOfWork.SaveChangesCount);
    }

    // Design §4 test 23 (D7, Q18): on a restaurant's behalf the recorded actor is still Admin.
    [Fact]
    public async Task Admin_cancel_records_admin_actor_cancels_delivery_and_releases_agent()
    {
        var (delivery, agent) = AcceptedWithAssignedAgent();
        _fulfillment.MarkReady(RestaurantId, TestData.UtcNow.AddMinutes(3));

        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            OrderId, new FulfillmentActor.Admin(TestData.AdminId), FulfillmentReasonCode.RestaurantRequested, Note: null));

        Assert.True(result.IsSuccess);
        Assert.Equal(CancellationActor.Admin, _fulfillment.CancelledBy);
        Assert.Equal(FulfillmentReasonCode.RestaurantRequested, _fulfillment.ReasonCode);
        Assert.Equal(DeliveryStatus.Cancelled, delivery.Status);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
        Assert.Equal(1, _unitOfWork.SaveChangesInsideTransactionCount);
    }

    // D7: an unclaimed delivery is cancelled too; there is no agent to free.
    [Fact]
    public async Task Admin_cancel_with_pending_delivery_cancels_it()
    {
        _fulfillment.Accept(RestaurantId, TestData.UtcNow.AddMinutes(1));
        var delivery = AddDelivery();

        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            OrderId, new FulfillmentActor.Admin(TestData.AdminId), FulfillmentReasonCode.NoDeliveryAgentAvailable, Note: null));

        Assert.True(result.IsSuccess);
        Assert.Equal(DeliveryStatus.Cancelled, delivery.Status);
        Assert.Null(delivery.AssignedAgentId);
    }

    // D7: before acceptance there is no delivery; an Admin may still cancel.
    [Fact]
    public async Task Admin_cancel_before_accept_needs_no_delivery()
    {
        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            OrderId, new FulfillmentActor.Admin(TestData.AdminId), FulfillmentReasonCode.SuspectedFraud, Note: null));

        Assert.True(result.IsSuccess);
        Assert.Equal(OrderFulfillmentStatus.Cancelled, _fulfillment.Status);
        Assert.Empty(_deliveries.Deliveries);
        Assert.Equal(1, _unitOfWork.SaveChangesInsideTransactionCount);
    }

    // Design §4 test 24 (D7): once handed over, nobody cancels; nothing is saved.
    [Fact]
    public async Task Cancel_after_handover_conflicts()
    {
        var (delivery, agent) = AcceptedWithAssignedAgent();
        _fulfillment.MarkReady(RestaurantId, TestData.UtcNow.AddMinutes(3));
        delivery.MarkArrivedAtRestaurant(AgentId, TestData.UtcNow.AddMinutes(4));
        delivery.MarkPickedUp(AgentId, TestData.UtcNow.AddMinutes(5));
        _fulfillment.HandOver(RestaurantId, TestData.UtcNow.AddMinutes(5));

        FulfillmentActor[] actors = [new FulfillmentActor.Admin(TestData.AdminId), new FulfillmentActor.Restaurant(RestaurantId)];
        foreach (var actor in actors)
        {
            var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
                OrderId, actor, FulfillmentReasonCode.Other, "Too late"));

            Assert.True(result.IsFailure);
            Assert.Equal(ApplicationErrorCategory.Conflict, result.Error!.Category);
            Assert.Equal(ApplicationErrorCodes.OrderNoLongerCancellable, result.Error.Code);
        }

        Assert.Equal(OrderFulfillmentStatus.HandedOver, _fulfillment.Status);
        Assert.Equal(DeliveryStatus.PickedUp, delivery.Status);
        Assert.Equal(DeliveryAgentStatus.Busy, agent.DeliveryAgentStatus);
        Assert.Equal(0, _unitOfWork.SaveChangesCount);
    }

    // D7: before acceptance the restaurant rejects; it does not cancel.
    [Fact]
    public async Task Restaurant_cancel_before_accept_conflicts()
    {
        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            OrderId, new FulfillmentActor.Restaurant(RestaurantId), FulfillmentReasonCode.KitchenIssue, Note: null));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCategory.Conflict, result.Error!.Category);
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, _fulfillment.Status);
        Assert.Equal(0, _unitOfWork.SaveChangesCount);
    }

    // D11: a restaurant may cancel only its own orders.
    [Fact]
    public async Task Another_restaurants_cancel_is_an_ownership_mismatch()
    {
        AcceptedWithAssignedAgent();

        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            OrderId, new FulfillmentActor.Restaurant(RestaurantId + 1), FulfillmentReasonCode.KitchenIssue, Note: null));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCategory.OwnershipMismatch, result.Error!.Category);
        Assert.Equal(OrderFulfillmentStatus.Accepted, _fulfillment.Status);
        Assert.Equal(0, _unitOfWork.SaveChangesCount);
    }

    // D13: Admin cancellation needs a code from the Admin list.
    [Theory]
    [InlineData(null, nameof(ReasonCodeRequiredException))]
    [InlineData(FulfillmentReasonCode.ChangedMind, nameof(ReasonCodeNotAllowedException))]
    public async Task Admin_cancel_with_invalid_reason_is_a_validation_error(
        FulfillmentReasonCode? reasonCode,
        string expectedCode)
    {
        var (delivery, agent) = AcceptedWithAssignedAgent();

        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            OrderId, new FulfillmentActor.Admin(TestData.AdminId), reasonCode, Note: null));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCategory.Validation, result.Error!.Category);
        Assert.Equal(expectedCode, result.Error.Code);
        Assert.Equal(DeliveryStatus.Assigned, delivery.Status);
        Assert.Equal(DeliveryAgentStatus.Busy, agent.DeliveryAgentStatus);
        Assert.Equal(0, _unitOfWork.SaveChangesCount);
    }

    [Fact]
    public async Task Cancel_unknown_order_returns_not_found()
    {
        var result = await CreateHandler().Handle(new CancelFulfillmentCommand(
            404, new FulfillmentActor.Admin(TestData.AdminId), FulfillmentReasonCode.SuspectedFraud, Note: null));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCategory.NotFound, result.Error!.Category);
        Assert.Equal(ApplicationErrorCodes.OrderNotFound, result.Error.Code);
    }

    private (Delivery Delivery, User Agent) AcceptedWithAssignedAgent()
    {
        _fulfillment.Accept(RestaurantId, TestData.UtcNow.AddMinutes(1));
        var delivery = AddDelivery();
        var agent = CreateAvailableAgent(AgentId);
        _users.Users.Add(agent);
        new DeliveryAssignmentDomainService().Assign(delivery, agent, TestData.UtcNow.AddMinutes(2));
        return (delivery, agent);
    }

    private Delivery AddDelivery()
    {
        var address = new DeliveryAddressSnapshot("Street", "Cairo", "10");
        var delivery = new Delivery(OrderId, 9, RestaurantId, "Restaurant 1", address, address, TestData.UtcNow.AddMinutes(1));
        TestIds.SetId(delivery, 500); // a saved delivery has an id; the Record entry names it
        _deliveries.Deliveries.Add(delivery);
        return delivery;
    }

    private static User CreateAvailableAgent(int id)
    {
        var agent = User.Register($"agent{id}@test.com", $"agent{id}@test.com", $"Agent {id}");
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        TestIds.SetId(agent, id);
        return agent;
    }

    private CancelFulfillmentHandler CreateHandler()
    {
        return new CancelFulfillmentHandler(
            _fulfillments,
            _deliveries,
            _users,
            new DeliveryAssignmentDomainService(),
            new FakeRecordEntryRepository(),
            new FakeClock { UtcNow = CancelledAt },
            _unitOfWork);
    }
}
