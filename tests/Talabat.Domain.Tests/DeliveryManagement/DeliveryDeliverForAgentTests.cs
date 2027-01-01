using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.DeliveryManagement;

/// <summary>
/// P8-T5b, spec 014 "Acting for others": after pickup an Admin marks a delivery delivered for an agent who can't. The
/// agent's own completion still needs them to be out for delivery (BR-DEL-008).
/// </summary>
public sealed class DeliveryDeliverForAgentTests
{
    private const int AgentId = 10;

    private static readonly DateTime CreatedAt = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = CreatedAt.AddMinutes(20);
    private static readonly DeliveryAddressSnapshot Address = new("Street", "City", "1", null);

    private readonly DeliveryAssignmentDomainService _service = new();

    // Nobody reported setting out, so no time is made up for it.
    [Theory]
    [InlineData(DeliveryStatus.PickedUp, null)]
    [InlineData(DeliveryStatus.OutForDelivery, 4)]
    public void A_picked_up_delivery_is_delivered_for_the_agent_and_frees_them(DeliveryStatus from, int? outAt)
    {
        var (delivery, agent) = DeliveryAt(from);

        _service.CompleteDeliveryForAgent(delivery, agent, Now);

        Assert.Equal(
            (DeliveryStatus.Delivered, (DateTime?)Now, outAt is { } minute ? CreatedAt.AddMinutes(minute) : null,
                (int?)AgentId),
            (delivery.Status, delivery.DeliveredAt, delivery.OutForDeliveryAt, delivery.AssignedAgentId));
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
    }

    [Theory]
    [InlineData(DeliveryStatus.Assigned)]
    [InlineData(DeliveryStatus.ArrivedAtRestaurant)]
    public void A_delivery_not_picked_up_yet_is_not_delivered(DeliveryStatus from)
    {
        var (delivery, agent) = DeliveryAt(from);

        Assert.Throws<InvalidDeliveryStatusTransitionException>(
            () => _service.CompleteDeliveryForAgent(delivery, agent, Now));

        AssertUnchanged(delivery, agent, from);
    }

    [Fact]
    public void A_delivery_is_not_delivered_for_someone_who_does_not_hold_it()
    {
        var (delivery, agent) = DeliveryAt(DeliveryStatus.PickedUp);
        var other = Agent(20);
        new DeliveryAssignmentDomainService().Assign(NewDelivery(), other, CreatedAt.AddMinutes(1));

        Assert.Throws<DeliveryAgentMismatchException>(
            () => _service.CompleteDeliveryForAgent(delivery, other, Now));

        AssertUnchanged(delivery, agent, DeliveryStatus.PickedUp);
        Assert.Equal(DeliveryAgentStatus.Busy, other.DeliveryAgentStatus);
    }

    [Fact]
    public void A_delivery_is_not_delivered_before_its_last_step()
    {
        var (delivery, agent) = DeliveryAt(DeliveryStatus.PickedUp);

        Assert.Throws<InvalidDeliveryTimestampException>(
            () => _service.CompleteDeliveryForAgent(delivery, agent, CreatedAt.AddMinutes(2)));

        AssertUnchanged(delivery, agent, DeliveryStatus.PickedUp);
    }

    [Fact]
    public void The_agents_own_completion_still_needs_them_out_for_delivery()
    {
        var (delivery, agent) = DeliveryAt(DeliveryStatus.PickedUp);

        Assert.Throws<InvalidDeliveryStatusTransitionException>(
            () => _service.CompleteDelivery(delivery, agent, Now));

        AssertUnchanged(delivery, agent, DeliveryStatus.PickedUp);
    }

    // The agent of a delivery that is over is free again. The answer is about the delivery, not about them.
    [Theory]
    [InlineData("complete")]
    [InlineData("complete for the agent")]
    [InlineData("fail")]
    [InlineData("release")]
    public void Acting_on_a_delivery_that_is_over_says_it_is_over(string action)
    {
        var (delivery, agent) = DeliveryAt(DeliveryStatus.OutForDelivery);
        _service.CompleteDelivery(delivery, agent, CreatedAt.AddMinutes(5));

        Action act = action switch
        {
            "complete" => () => _service.CompleteDelivery(delivery, agent, Now),
            "complete for the agent" => () => _service.CompleteDeliveryForAgent(delivery, agent, Now),
            "fail" => () => _service.FailDelivery(
                delivery, agent, FulfillmentReasonCode.CustomerUnreachable, note: null, Now),
            _ => () => _service.ReleaseDelivery(delivery, agent, Now)
        };

        Assert.Throws<DeliveryTerminalStateException>(act);

        Assert.Equal(
            (DeliveryStatus.Delivered, (DateTime?)CreatedAt.AddMinutes(5)), (delivery.Status, delivery.DeliveredAt));
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
    }

    private static void AssertUnchanged(Delivery delivery, User agent, DeliveryStatus status)
    {
        Assert.Equal((status, (DateTime?)null), (delivery.Status, delivery.DeliveredAt));
        Assert.Equal(DeliveryAgentStatus.Busy, agent.DeliveryAgentStatus);
    }

    // Claimed at 1, arrived at 2, picked up at 3, out at 4.
    private static (Delivery Delivery, User Agent) DeliveryAt(DeliveryStatus status)
    {
        var agent = Agent(AgentId);
        var delivery = NewDelivery();
        new DeliveryAssignmentDomainService().Assign(delivery, agent, CreatedAt.AddMinutes(1));

        if (status >= DeliveryStatus.ArrivedAtRestaurant)
        {
            delivery.MarkArrivedAtRestaurant(AgentId, CreatedAt.AddMinutes(2));
        }

        if (status >= DeliveryStatus.PickedUp)
        {
            delivery.MarkPickedUp(AgentId, CreatedAt.AddMinutes(3));
        }

        if (status == DeliveryStatus.OutForDelivery)
        {
            delivery.MarkOutForDelivery(AgentId, CreatedAt.AddMinutes(4));
        }

        return (delivery, agent);
    }

    private static Delivery NewDelivery() => new(300, 1, 1, "Cairo Grill", Address, Address, CreatedAt);

    private static User Agent(int id)
    {
        var agent = User.Register("agent@test.com", "agent@test.com", "Agent");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(agent, id);
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        return agent;
    }
}
