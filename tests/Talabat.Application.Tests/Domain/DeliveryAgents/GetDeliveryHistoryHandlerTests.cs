using Talabat.Application.Common.Results;
using Talabat.Application.DeliveryAgents.GetDeliveryHistory;
using Talabat.Application.Tests.TestDoubles;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Tests.Domain.DeliveryAgents;

public sealed class GetDeliveryHistoryHandlerTests
{
    private static readonly DeliveryAddressSnapshot Address = new("Street", "City", "1", null);
    private static readonly DateTime Now = new(2026, 7, 21, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Handle_GetDeliveryHistory_WhenHistoryExists_ShouldReturnList()
    {
        var agent = CreateAvailableAgent(10);
        var delivered = CreateDeliveredDelivery(1, 10);
        var assigned = CreateAssignedDelivery(2, 10);
        var handler = CreateHandler(delivered, assigned);

        var result = await handler.Handle(new GetDeliveryHistoryQuery(agent.Id));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(2, result.Value.Count);
        Assert.Null(typeof(DeliveryHistoryDto).GetProperty("CustomerId"));
        Assert.Null(typeof(DeliveryHistoryDto).GetProperty("CustomerPhoneNumber"));
    }

    [Fact]
    public async Task Handle_GetDeliveryHistory_WhenNoHistory_ShouldReturnEmptyList()
    {
        var agent = CreateAvailableAgent(10);
        var handler = CreateHandler();

        var result = await handler.Handle(new GetDeliveryHistoryQuery(agent.Id));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Empty(result.Value);
    }

    // Design Q20: a delivery cancelled with its order shows the order's cancellation reason; a delivery cancelled
    // while its order lives on (no cancellation reason on the fulfillment's side) shows none.
    [Fact]
    public async Task History_shows_the_reason_code_only_when_the_order_was_cancelled()
    {
        var agent = CreateAvailableAgent(10);
        var service = new DeliveryAssignmentDomainService();
        var cancelledOrder = new Delivery(1, 1, 1, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(cancelledOrder, 1);
        service.Assign(cancelledOrder, agent, Now.AddMinutes(1));
        service.CancelDelivery(cancelledOrder, agent, Now.AddMinutes(2));
        var orderStillAlive = new Delivery(2, 1, 1, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(orderStillAlive, 2);
        service.Assign(orderStillAlive, agent, Now.AddMinutes(3));
        service.CancelDelivery(orderStillAlive, agent, Now.AddMinutes(4));

        var fulfillments = new FakeOrderFulfillmentRepository();
        var cancelled = new OrderFulfillment(1, 1, Now, TimeSpan.FromMinutes(10));
        cancelled.CancelByAdmin(FulfillmentReasonCode.SuspectedFraud, note: null, Now.AddMinutes(1));
        var rejected = new OrderFulfillment(2, 1, Now, TimeSpan.FromMinutes(10));
        rejected.Reject(1, FulfillmentReasonCode.RestaurantBusy, note: null, Now.AddMinutes(1));
        fulfillments.Fulfillments.AddRange([cancelled, rejected]);

        var deliveries = new FakeDeliveryRepository();
        deliveries.Deliveries.AddRange([cancelledOrder, orderStillAlive]);
        var handler = new GetDeliveryHistoryHandler(deliveries, fulfillments);

        var result = await handler.Handle(new GetDeliveryHistoryQuery(agent.Id));

        Assert.True(result.IsSuccess);
        Assert.Equal(FulfillmentReasonCode.SuspectedFraud, result.Value!.Single(d => d.OrderId == 1).ReasonCode);
        Assert.Null(result.Value!.Single(d => d.OrderId == 2).ReasonCode);
    }

    // Design D19 (frontend), BR-DEL-018: a failed delivery shows the reason the agent reported, which lives on the
    // delivery itself, not on the order's fulfillment.
    [Fact]
    public async Task History_shows_the_reason_the_agent_reported_for_a_failed_delivery()
    {
        var agent = CreateAvailableAgent(10);
        var service = new DeliveryAssignmentDomainService();
        var failed = new Delivery(3, 1, 1, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(failed, 3);
        service.Assign(failed, agent, Now.AddMinutes(1));
        failed.MarkArrivedAtRestaurant(agent.Id, Now.AddMinutes(2));
        failed.MarkPickedUp(agent.Id, Now.AddMinutes(3));
        service.FailDelivery(failed, agent, FulfillmentReasonCode.WrongAddress, note: null, Now.AddMinutes(4));

        var deliveries = new FakeDeliveryRepository();
        deliveries.Deliveries.Add(failed);
        var handler = new GetDeliveryHistoryHandler(deliveries, new FakeOrderFulfillmentRepository());

        var result = await handler.Handle(new GetDeliveryHistoryQuery(agent.Id));

        Assert.True(result.IsSuccess);
        var record = Assert.Single(result.Value!);
        Assert.Equal(DeliveryStatus.Failed, record.Status);
        Assert.Equal(FulfillmentReasonCode.WrongAddress, record.ReasonCode);
    }

    private static User CreateAvailableAgent(int id)
    {
        var agent = User.Register($"agent{id}@test.com", $"agent{id}@test.com", $"Agent {id}");
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        agent.UpdateLocation(new GeoLocation(30.0m, 31.0m));
        TestIds.SetId(agent, id);
        return agent;
    }

    private static Delivery CreatePendingDelivery(int id)
    {
        var delivery = new Delivery(1, 1, 1, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(delivery, id);
        return delivery;
    }

    private static Delivery CreateAssignedDelivery(int id, int agentId)
    {
        var delivery = CreatePendingDelivery(id);
        delivery.AssignAgent(agentId, Now.AddMinutes(1));
        return delivery;
    }

    private static Delivery CreateDeliveredDelivery(int id, int agentId)
    {
        var delivery = CreateAssignedDelivery(id, agentId);
        delivery.MarkArrivedAtRestaurant(agentId, Now.AddMinutes(2));
        delivery.MarkPickedUp(agentId, Now.AddMinutes(3));
        delivery.MarkOutForDelivery(agentId, Now.AddMinutes(4));
        delivery.MarkDelivered(agentId, Now.AddMinutes(5));
        return delivery;
    }

    private static GetDeliveryHistoryHandler CreateHandler(params Delivery[] deliveries)
    {
        var deliveryRepository = new FakeDeliveryRepository();
        foreach (var delivery in deliveries)
        {
            deliveryRepository.Deliveries.Add(delivery);
        }

        return new GetDeliveryHistoryHandler(deliveryRepository, new FakeOrderFulfillmentRepository());
    }
}
