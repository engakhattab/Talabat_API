using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.DeliveryManagement;

/// <summary>P8-T5a, spec 014 "Acting for others": an Admin sends a Delivery Agent, who isn't asked.</summary>
public sealed class DeliverySendAgentTests
{
    private static readonly DateTime CreatedAt = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = CreatedAt.AddMinutes(20);
    private static readonly DeliveryAddressSnapshot Address = new("Street", "City", "1", null);

    private readonly DeliveryAssignmentDomainService _service = new();

    [Fact]
    public void An_agent_seen_exactly_15_minutes_ago_is_sent()
    {
        var delivery = NewDelivery();
        var agent = AvailableAgent(10);

        _service.SendAgent(delivery, agent, SeenAt(agent, Now.AddMinutes(-15)), Now);

        Assert.Equal((DeliveryStatus.Assigned, (int?)10, (DateTime?)Now),
            (delivery.Status, delivery.AssignedAgentId, delivery.AssignedAt));
        Assert.Equal(DeliveryAgentStatus.Busy, agent.DeliveryAgentStatus);
    }

    [Fact]
    public void An_agent_seen_one_tick_more_than_15_minutes_ago_is_refused()
    {
        var delivery = NewDelivery();
        var agent = AvailableAgent(10);

        Assert.Throws<AgentNotSeenRecentlyException>(
            () => _service.SendAgent(delivery, agent, SeenAt(agent, Now.AddMinutes(-15).AddTicks(-1)), Now));

        AssertWaiting(delivery);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_agent_nobody_has_seen_is_refused(bool hasAnOpenPeriod)
    {
        var delivery = NewDelivery();
        var agent = AvailableAgent(10);

        Assert.Throws<AgentNotSeenRecentlyException>(
            () => _service.SendAgent(delivery, agent, hasAnOpenPeriod ? SeenAt(agent, null) : null, Now));

        AssertWaiting(delivery);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
    }

    [Fact]
    public void An_agent_who_is_not_available_is_told_so_and_not_that_they_were_not_seen()
    {
        var agent = AvailableAgent(10);
        agent.GoOffline();

        Assert.Throws<AgentNotAvailableException>(
            () => _service.SendAgent(NewDelivery(), agent, openPeriod: null, Now));
    }

    [Fact]
    public void A_replacement_frees_the_first_agent_and_makes_the_second_busy()
    {
        var (delivery, first) = HeldDelivery();
        var second = AvailableAgent(20);

        _service.SendAgent(delivery, second, SeenAt(second, Now), Now, released: first);

        Assert.Equal((DeliveryStatus.Assigned, (int?)20), (delivery.Status, delivery.AssignedAgentId));
        Assert.Equal(DeliveryAgentStatus.Available, first.DeliveryAgentStatus);
        Assert.Equal(DeliveryAgentStatus.Busy, second.DeliveryAgentStatus);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_refused_replacement_changes_nothing(bool offline, bool unseen)
    {
        var (delivery, first) = HeldDelivery();
        var second = AvailableAgent(20);
        if (offline)
        {
            second.GoOffline();
        }

        var period = SeenAt(second, unseen ? Now.AddHours(-1) : Now);
        var before = delivery.AssignedAt;

        Assert.ThrowsAny<DomainException>(
            () => _service.SendAgent(delivery, second, period, Now, released: first));

        Assert.Equal((DeliveryStatus.Assigned, (int?)10, before),
            (delivery.Status, delivery.AssignedAgentId, delivery.AssignedAt));
        Assert.Equal(DeliveryAgentStatus.Busy, first.DeliveryAgentStatus);
        Assert.Equal(
            offline ? DeliveryAgentStatus.Offline : DeliveryAgentStatus.Available, second.DeliveryAgentStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_delivery_that_is_over_is_refused_before_anything_is_said_about_an_agent(bool nameTheHolder)
    {
        var (delivery, first) = HeldDelivery();
        _service.CancelDelivery(delivery, first, CreatedAt.AddMinutes(2));
        var neverSeen = AvailableAgent(20);

        Assert.Throws<DeliveryTerminalStateException>(
            () => _service.SendAgent(
                delivery, neverSeen, SeenAt(neverSeen, null), Now, released: nameTheHolder ? first : null));

        Assert.Equal((DeliveryStatus.Cancelled, (int?)10), (delivery.Status, delivery.AssignedAgentId));
        Assert.Equal(DeliveryAgentStatus.Available, first.DeliveryAgentStatus);
        Assert.Equal(DeliveryAgentStatus.Available, neverSeen.DeliveryAgentStatus);
    }

    private static Delivery NewDelivery() => new(300, 1, 1, "Cairo Grill", Address, Address, CreatedAt);

    private (Delivery Delivery, User Agent) HeldDelivery()
    {
        var delivery = NewDelivery();
        var agent = AvailableAgent(10);
        _service.Assign(delivery, agent, CreatedAt.AddMinutes(1));
        return (delivery, agent);
    }

    private static User AvailableAgent(int id)
    {
        var agent = User.Register($"agent{id}@test.com", $"agent{id}@test.com", "Sent Agent");
        agent.Id = id;
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        return agent;
    }

    private static AvailabilityPeriod SeenAt(User agent, DateTime? lastSeenAt) =>
        new(agent.Id, DeliveryAgentStatus.Available, CreatedAt.AddHours(-2), lastSeenAt);

    private static void AssertWaiting(Delivery delivery) =>
        Assert.Equal((DeliveryStatus.PendingAssignment, (int?)null), (delivery.Status, delivery.AssignedAgentId));
}
