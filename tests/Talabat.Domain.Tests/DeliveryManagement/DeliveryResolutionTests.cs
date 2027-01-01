using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.DeliveryManagement;

/// <summary>
/// P8-T5b, spec 014 "Acting for others": one Resolution per failed delivery, never edited. The delivery stays Failed.
/// </summary>
public sealed class DeliveryResolutionTests
{
    private static readonly DateTime CreatedAt = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime FailedAt = CreatedAt.AddMinutes(30);
    private static readonly DateTime Now = CreatedAt.AddMinutes(40);
    private static readonly DeliveryAddressSnapshot Address = new("Street", "City", "1", null);

    [Theory]
    [InlineData(ResolutionOutcome.CustomerReordered, null)]
    [InlineData(ResolutionOutcome.CustomerNoLongerWantsIt, null)]
    [InlineData(ResolutionOutcome.CustomerNotReached, null)]
    [InlineData(ResolutionOutcome.Other, "Paid back in cash")]
    public void A_failed_delivery_is_resolved_and_stays_failed(ResolutionOutcome outcome, string? note)
    {
        var delivery = DeliveryAt(DeliveryStatus.Failed);

        delivery.Resolve(outcome, note, Now);

        Assert.Equal(
            (DeliveryStatus.Failed, (ResolutionOutcome?)outcome, note, (DateTime?)Now, (DateTime?)FailedAt),
            (delivery.Status, delivery.ResolutionOutcome, delivery.ResolutionNote, delivery.ResolvedAt,
                delivery.FailedAt));
    }

    [Theory]
    [InlineData(DeliveryStatus.PendingAssignment)]
    [InlineData(DeliveryStatus.Assigned)]
    [InlineData(DeliveryStatus.ArrivedAtRestaurant)]
    [InlineData(DeliveryStatus.PickedUp)]
    [InlineData(DeliveryStatus.OutForDelivery)]
    [InlineData(DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.Cancelled)]
    public void A_delivery_that_did_not_fail_is_not_resolved(DeliveryStatus status)
    {
        var delivery = DeliveryAt(status);

        Assert.Throws<DeliveryNotFailedException>(
            () => delivery.Resolve(ResolutionOutcome.CustomerReordered, note: null, Now));

        AssertUnresolved(delivery);
    }

    [Fact]
    public void A_second_resolution_is_refused_and_the_first_kept()
    {
        var delivery = DeliveryAt(DeliveryStatus.Failed);
        delivery.Resolve(ResolutionOutcome.CustomerReordered, "Order 12", Now);

        Assert.Throws<DeliveryAlreadyResolvedException>(
            () => delivery.Resolve(ResolutionOutcome.CustomerNotReached, note: null, Now.AddMinutes(1)));

        Assert.Equal(
            ((ResolutionOutcome?)ResolutionOutcome.CustomerReordered, "Order 12", (DateTime?)Now),
            (delivery.ResolutionOutcome, delivery.ResolutionNote, delivery.ResolvedAt));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Other_needs_a_note(string? note)
    {
        var delivery = DeliveryAt(DeliveryStatus.Failed);

        Assert.Throws<NoteRequiredException>(() => delivery.Resolve(ResolutionOutcome.Other, note, Now));

        AssertUnresolved(delivery);
    }

    [Fact]
    public void An_outcome_that_does_not_exist_is_refused()
    {
        var delivery = DeliveryAt(DeliveryStatus.Failed);

        Assert.Throws<ArgumentOutOfRangeException>(() => delivery.Resolve((ResolutionOutcome)99, "Why", Now));

        AssertUnresolved(delivery);
    }

    [Theory]
    [InlineData("  Ordered again  ", "Ordered again")]
    [InlineData("   ", null)]
    public void The_note_is_trimmed_and_a_blank_one_is_none(string note, string? kept)
    {
        var delivery = DeliveryAt(DeliveryStatus.Failed);

        delivery.Resolve(ResolutionOutcome.CustomerReordered, note, Now);

        Assert.Equal(kept, delivery.ResolutionNote);
    }

    [Fact]
    public void A_note_of_500_characters_fits_and_501_does_not()
    {
        var delivery = DeliveryAt(DeliveryStatus.Failed);

        Assert.Throws<ReasonNoteTooLongException>(
            () => delivery.Resolve(ResolutionOutcome.Other, new string('a', 501), Now));
        AssertUnresolved(delivery);
        delivery.Resolve(ResolutionOutcome.Other, new string('a', 500), Now);

        Assert.Equal(500, delivery.ResolutionNote?.Length);
    }

    [Fact]
    public void A_resolution_is_not_dated_before_the_failure()
    {
        var delivery = DeliveryAt(DeliveryStatus.Failed);

        Assert.Throws<InvalidDeliveryTimestampException>(
            () => delivery.Resolve(ResolutionOutcome.CustomerNotReached, note: null, FailedAt.AddTicks(-1)));

        AssertUnresolved(delivery);
    }

    private static void AssertUnresolved(Delivery delivery) =>
        Assert.Equal(
            ((ResolutionOutcome?)null, (string?)null, (DateTime?)null),
            (delivery.ResolutionOutcome, delivery.ResolutionNote, delivery.ResolvedAt));

    private static Delivery DeliveryAt(DeliveryStatus status)
    {
        var delivery = new Delivery(300, 1, 1, "Cairo Grill", Address, Address, CreatedAt);

        if (status == DeliveryStatus.PendingAssignment)
        {
            return delivery;
        }

        if (status == DeliveryStatus.Cancelled)
        {
            delivery.Cancel(FailedAt);
            return delivery;
        }

        var service = new DeliveryAssignmentDomainService();
        var agent = User.Register("agent@test.com", "agent@test.com", "Agent");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(agent, 10);
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        service.Assign(delivery, agent, CreatedAt.AddMinutes(1));

        if (status >= DeliveryStatus.ArrivedAtRestaurant)
        {
            delivery.MarkArrivedAtRestaurant(agent.Id, CreatedAt.AddMinutes(2));
        }

        if (status >= DeliveryStatus.PickedUp)
        {
            delivery.MarkPickedUp(agent.Id, CreatedAt.AddMinutes(3));
        }

        if (status == DeliveryStatus.OutForDelivery)
        {
            delivery.MarkOutForDelivery(agent.Id, CreatedAt.AddMinutes(4));
        }
        else if (status == DeliveryStatus.Delivered)
        {
            service.CompleteDeliveryForAgent(delivery, agent, FailedAt);
        }
        else if (status == DeliveryStatus.Failed)
        {
            service.FailDelivery(delivery, agent, FulfillmentReasonCode.CustomerUnreachable, note: null, FailedAt);
        }

        return delivery;
    }
}
