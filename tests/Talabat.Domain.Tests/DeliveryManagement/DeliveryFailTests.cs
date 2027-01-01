using System.Reflection;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.DeliveryManagement;

/// <summary>
/// Design §4 test 14 (D8, BR-DEL-018): a delivery fails only once the food is with the agent; before pickup the agent
/// releases instead. A failure records a delivery-failure reason code (D13) and frees the agent. The assigned agent
/// reports it, or an Admin for them (P8-T5b): the rule here is the same for both.
/// </summary>
public sealed class DeliveryFailTests
{
    private const int AgentId = 10;

    private static readonly DateTime CreatedAt =
        new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DeliveryAddressSnapshot Address = new("Street", "City", "1", null);

    private readonly DeliveryAssignmentDomainService _service = new();

    // Design §4 test 14.
    [Theory]
    [InlineData(DeliveryStatus.Assigned)]
    [InlineData(DeliveryStatus.ArrivedAtRestaurant)]
    public void Fail_before_pickup_throws(DeliveryStatus from)
    {
        var (delivery, agent) = CreateDeliveryIn(from);

        Assert.Throws<InvalidDeliveryStatusTransitionException>(
            () => _service.FailDelivery(
                delivery, agent, FulfillmentReasonCode.CustomerUnreachable, note: null, CreatedAt.AddMinutes(10)));

        Assert.Equal(from, delivery.Status);
        Assert.Null(delivery.FailedAt);
        Assert.Null(delivery.FailureReasonCode);
        Assert.Equal(DeliveryAgentStatus.Busy, agent.DeliveryAgentStatus);
    }

    // Design §4 test 14.
    [Theory]
    [InlineData(DeliveryStatus.PickedUp)]
    [InlineData(DeliveryStatus.OutForDelivery)]
    public void Fail_after_pickup_records_reason_code(DeliveryStatus from)
    {
        var (delivery, agent) = CreateDeliveryIn(from);

        _service.FailDelivery(
            delivery, agent, FulfillmentReasonCode.WrongAddress, "  Building does not exist  ", CreatedAt.AddMinutes(10));

        Assert.Equal(DeliveryStatus.Failed, delivery.Status);
        Assert.Equal(FulfillmentReasonCode.WrongAddress, delivery.FailureReasonCode);
        Assert.Equal("Building does not exist", delivery.FailureReason);
        Assert.Equal(CreatedAt.AddMinutes(10), delivery.FailedAt);
        Assert.Equal(AgentId, delivery.AssignedAgentId);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
    }

    // D13: the note is optional except for Other.
    [Fact]
    public void Fail_without_note_records_only_the_reason_code()
    {
        var (delivery, agent) = CreateDeliveryIn(DeliveryStatus.OutForDelivery);

        _service.FailDelivery(
            delivery, agent, FulfillmentReasonCode.CustomerRefused, note: null, CreatedAt.AddMinutes(10));

        Assert.Equal(FulfillmentReasonCode.CustomerRefused, delivery.FailureReasonCode);
        Assert.Null(delivery.FailureReason);
    }

    // D13: a failure always records a reason code.
    [Fact]
    public void Fail_without_reason_code_throws()
    {
        var (delivery, agent) = CreateDeliveryIn(DeliveryStatus.PickedUp);

        Assert.Throws<ReasonCodeRequiredException>(
            () => _service.FailDelivery(delivery, agent, reasonCode: null, note: null, CreatedAt.AddMinutes(10)));
        Assert.Equal(DeliveryStatus.PickedUp, delivery.Status);
    }

    // D13: a code is valid only for its own action.
    [Theory]
    [InlineData(FulfillmentReasonCode.KitchenIssue)]
    [InlineData(FulfillmentReasonCode.ChangedMind)]
    [InlineData(FulfillmentReasonCode.SuspectedFraud)]
    public void Fail_with_a_code_of_another_action_throws(FulfillmentReasonCode code)
    {
        var (delivery, agent) = CreateDeliveryIn(DeliveryStatus.PickedUp);

        Assert.Throws<ReasonCodeNotAllowedException>(
            () => _service.FailDelivery(delivery, agent, code, note: null, CreatedAt.AddMinutes(10)));
        Assert.Equal(DeliveryStatus.PickedUp, delivery.Status);
    }

    // D13.
    [Fact]
    public void Fail_with_other_requires_a_note()
    {
        var (delivery, agent) = CreateDeliveryIn(DeliveryStatus.PickedUp);

        Assert.Throws<ReasonNoteRequiredException>(
            () => _service.FailDelivery(
                delivery, agent, FulfillmentReasonCode.Other, note: "   ", CreatedAt.AddMinutes(10)));
        Assert.Equal(DeliveryStatus.PickedUp, delivery.Status);
    }

    private static (Delivery Delivery, User Agent) CreateDeliveryIn(DeliveryStatus status)
    {
        var agent = User.Register("agent@test.com", "agent@test.com", "Agent");
        SetId(agent, AgentId);
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        agent.UpdateLocation(new GeoLocation(30.0m, 31.0m));

        var delivery = new Delivery(300, 1, 1, "Cairo Grill", Address, Address, CreatedAt);
        new DeliveryAssignmentDomainService().Assign(delivery, agent, CreatedAt.AddMinutes(1));

        if (status == DeliveryStatus.Assigned)
        {
            return (delivery, agent);
        }

        delivery.MarkArrivedAtRestaurant(AgentId, CreatedAt.AddMinutes(2));

        if (status == DeliveryStatus.ArrivedAtRestaurant)
        {
            return (delivery, agent);
        }

        delivery.MarkPickedUp(AgentId, CreatedAt.AddMinutes(3));

        if (status == DeliveryStatus.PickedUp)
        {
            return (delivery, agent);
        }

        delivery.MarkOutForDelivery(AgentId, CreatedAt.AddMinutes(4));
        return (delivery, agent);
    }

    private static void SetId(User user, int id) =>
        typeof(User).GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(user, id);
}
