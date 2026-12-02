using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Exceptions;

namespace Talabat.Domain.Tests.RestaurantOperations;

public sealed class OrderFulfillmentTests
{
    private const int OrderId = 300;
    private const int RestaurantId = 1;

    private static readonly DateTime PlacedAt =
        new(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan AcceptanceWindow = TimeSpan.FromMinutes(10);

    // Design §4 test 1 (D2, D10).
    [Fact]
    public void New_fulfillment_starts_awaiting_restaurant_with_acceptance_deadline()
    {
        var fulfillment = new OrderFulfillment(OrderId, RestaurantId, PlacedAt, AcceptanceWindow);

        Assert.Equal(OrderId, fulfillment.OrderId);
        Assert.Equal(RestaurantId, fulfillment.RestaurantId);
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, fulfillment.Status);
        Assert.Equal(PlacedAt, fulfillment.PlacedAt);
        Assert.Equal(PlacedAt.AddMinutes(10), fulfillment.AcceptanceDeadline);
        Assert.Equal(PlacedAt, fulfillment.CreatedAt);
        Assert.Null(fulfillment.AcceptedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Acceptance_window_must_be_positive(int minutes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new OrderFulfillment(OrderId, RestaurantId, PlacedAt, TimeSpan.FromMinutes(minutes)));
    }

    // Design §4 test 2, pulled forward into T1: Accept is the transition tests 9, 10 and 28 exercise.
    [Fact]
    public void Accept_from_awaiting_restaurant_sets_accepted_and_timestamp()
    {
        var fulfillment = NewFulfillment();
        var acceptedAt = PlacedAt.AddMinutes(3);

        fulfillment.Accept(RestaurantId, acceptedAt);

        Assert.Equal(OrderFulfillmentStatus.Accepted, fulfillment.Status);
        Assert.Equal(acceptedAt, fulfillment.AcceptedAt);
    }

    [Fact]
    public void Accept_only_from_awaiting_restaurant()
    {
        var fulfillment = NewFulfillment();
        fulfillment.Accept(RestaurantId, PlacedAt.AddMinutes(1));

        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            fulfillment.Accept(RestaurantId, PlacedAt.AddMinutes(2)));
    }

    // Design §4 test 9.
    [Fact]
    public void Wrong_restaurant_id_throws_mismatch()
    {
        var fulfillment = NewFulfillment();

        Assert.Throws<OrderFulfillmentRestaurantMismatchException>(() =>
            fulfillment.Accept(RestaurantId + 1, PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, fulfillment.Status);
    }

    // Design §4 test 10.
    [Fact]
    public void Transition_timestamps_must_be_utc_and_monotonic()
    {
        var localPlacedAt = DateTime.SpecifyKind(PlacedAt, DateTimeKind.Local);
        Assert.Throws<ArgumentException>(() =>
            new OrderFulfillment(OrderId, RestaurantId, localPlacedAt, AcceptanceWindow));

        var fulfillment = NewFulfillment();
        var unspecifiedTime = DateTime.SpecifyKind(PlacedAt.AddMinutes(1), DateTimeKind.Unspecified);
        Assert.Throws<ArgumentException>(() => fulfillment.Accept(RestaurantId, unspecifiedTime));

        Assert.Throws<InvalidOrderFulfillmentTimestampException>(() =>
            fulfillment.Accept(RestaurantId, PlacedAt.AddTicks(-1)));

        fulfillment.Accept(RestaurantId, PlacedAt);
        Assert.Equal(PlacedAt, fulfillment.AcceptedAt);
    }

    // Design §4 test 4 (D2).
    [Fact]
    public void Start_preparing_only_from_accepted()
    {
        var awaiting = NewFulfillment();
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            awaiting.StartPreparing(RestaurantId, PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, awaiting.Status);

        var fulfillment = AcceptedFulfillment();
        var preparingAt = PlacedAt.AddMinutes(4);

        fulfillment.StartPreparing(RestaurantId, preparingAt);

        Assert.Equal(OrderFulfillmentStatus.Preparing, fulfillment.Status);
        Assert.Equal(preparingAt, fulfillment.PreparingAt);
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            fulfillment.StartPreparing(RestaurantId, PlacedAt.AddMinutes(5)));
    }

    // Design §4 test 5 (D2): skipping Preparing is allowed for instant items.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mark_ready_from_accepted_or_preparing(bool startPreparingFirst)
    {
        var fulfillment = AcceptedFulfillment();
        if (startPreparingFirst)
        {
            fulfillment.StartPreparing(RestaurantId, PlacedAt.AddMinutes(4));
        }

        var readyAt = PlacedAt.AddMinutes(15);

        fulfillment.MarkReady(RestaurantId, readyAt);

        Assert.Equal(OrderFulfillmentStatus.ReadyForPickup, fulfillment.Status);
        Assert.Equal(readyAt, fulfillment.ReadyAt);
    }

    // Design §4 test 5 (D2).
    [Fact]
    public void Mark_ready_from_other_states_throws()
    {
        var awaiting = NewFulfillment();
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            awaiting.MarkReady(RestaurantId, PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, awaiting.Status);

        var ready = AcceptedFulfillment();
        ready.MarkReady(RestaurantId, PlacedAt.AddMinutes(10));
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            ready.MarkReady(RestaurantId, PlacedAt.AddMinutes(11)));
    }

    // Design §4 test 9: every restaurant-side transition is guarded by RestaurantId.
    [Fact]
    public void Wrong_restaurant_id_throws_mismatch_on_preparing_and_ready()
    {
        var fulfillment = AcceptedFulfillment();

        Assert.Throws<OrderFulfillmentRestaurantMismatchException>(() =>
            fulfillment.StartPreparing(RestaurantId + 1, PlacedAt.AddMinutes(2)));
        Assert.Throws<OrderFulfillmentRestaurantMismatchException>(() =>
            fulfillment.MarkReady(RestaurantId + 1, PlacedAt.AddMinutes(2)));
        Assert.Equal(OrderFulfillmentStatus.Accepted, fulfillment.Status);

        fulfillment.MarkReady(RestaurantId, PlacedAt.AddMinutes(3));
        Assert.Throws<OrderFulfillmentRestaurantMismatchException>(() =>
            fulfillment.HandOver(RestaurantId + 1, PlacedAt.AddMinutes(4)));
        Assert.Equal(OrderFulfillmentStatus.ReadyForPickup, fulfillment.Status);
    }

    // Design §4 test 6 (D2, D5): only the pickup workflow hands over, and only once the food is ready.
    [Fact]
    public void Hand_over_only_from_ready_for_pickup()
    {
        var awaiting = NewFulfillment();
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            awaiting.HandOver(RestaurantId, PlacedAt.AddMinutes(1)));

        var accepted = AcceptedFulfillment();
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            accepted.HandOver(RestaurantId, PlacedAt.AddMinutes(2)));

        var preparing = AcceptedFulfillment();
        preparing.StartPreparing(RestaurantId, PlacedAt.AddMinutes(2));
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            preparing.HandOver(RestaurantId, PlacedAt.AddMinutes(3)));
        Assert.Equal(OrderFulfillmentStatus.Preparing, preparing.Status);

        var ready = AcceptedFulfillment();
        ready.MarkReady(RestaurantId, PlacedAt.AddMinutes(10));
        var handedOverAt = PlacedAt.AddMinutes(12);

        ready.HandOver(RestaurantId, handedOverAt);

        Assert.Equal(OrderFulfillmentStatus.HandedOver, ready.Status);
        Assert.Equal(handedOverAt, ready.HandedOverAt);
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            ready.HandOver(RestaurantId, PlacedAt.AddMinutes(13)));
    }

    // Design §4 test 3 (D2, D13): a rejection records a reject reason code, its note and when it happened.
    [Fact]
    public void Reject_requires_a_reject_reason_code()
    {
        var fulfillment = NewFulfillment();
        var rejectedAt = PlacedAt.AddMinutes(2);

        Assert.Throws<ReasonCodeRequiredException>(() =>
            fulfillment.Reject(RestaurantId, reasonCode: null, note: null, rejectedAt));
        Assert.Throws<ReasonCodeNotAllowedException>(() =>
            fulfillment.Reject(RestaurantId, FulfillmentReasonCode.ChangedMind, note: null, rejectedAt));
        Assert.Throws<ReasonCodeNotAllowedException>(() =>
            fulfillment.Reject(RestaurantId, (FulfillmentReasonCode)0, note: null, rejectedAt));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, fulfillment.Status);

        fulfillment.Reject(RestaurantId, FulfillmentReasonCode.RestaurantBusy, "  Friday rush  ", rejectedAt);

        Assert.Equal(OrderFulfillmentStatus.Rejected, fulfillment.Status);
        Assert.Equal(FulfillmentReasonCode.RestaurantBusy, fulfillment.ReasonCode);
        Assert.Equal("Friday rush", fulfillment.ReasonNote);
        Assert.Equal(rejectedAt, fulfillment.RejectedAt);
        Assert.Null(fulfillment.CancelledBy);
        Assert.Null(fulfillment.AcceptedAt);
    }

    // Design §4 test 3 (D2, D7).
    [Fact]
    public void Reject_only_from_awaiting_restaurant()
    {
        var accepted = AcceptedFulfillment();
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            accepted.Reject(RestaurantId, FulfillmentReasonCode.ItemsUnavailable, note: null, PlacedAt.AddMinutes(2)));
        Assert.Equal(OrderFulfillmentStatus.Accepted, accepted.Status);
        Assert.Null(accepted.ReasonCode);

        var rejected = NewFulfillment();
        rejected.Reject(RestaurantId, FulfillmentReasonCode.RestaurantClosing, note: null, PlacedAt.AddMinutes(1));
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            rejected.Reject(RestaurantId, FulfillmentReasonCode.RestaurantBusy, note: null, PlacedAt.AddMinutes(2)));
        Assert.Throws<InvalidOrderFulfillmentStatusTransitionException>(() =>
            rejected.Accept(RestaurantId, PlacedAt.AddMinutes(2)));
        Assert.Equal(FulfillmentReasonCode.RestaurantClosing, rejected.ReasonCode);

        var otherRestaurant = NewFulfillment();
        Assert.Throws<OrderFulfillmentRestaurantMismatchException>(() =>
            otherRestaurant.Reject(RestaurantId + 1, FulfillmentReasonCode.RestaurantBusy, note: null, PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, otherRestaurant.Status);
    }

    // Design D7 (customer row): the customer may cancel only while the order awaits the restaurant; a reason is
    // optional.
    [Fact]
    public void Customer_cancel_from_awaiting_restaurant_records_customer_and_optional_reason()
    {
        var withoutReason = NewFulfillment();
        var cancelledAt = PlacedAt.AddMinutes(1);

        withoutReason.CancelByCustomer(reasonCode: null, note: null, cancelledAt);

        Assert.Equal(OrderFulfillmentStatus.Cancelled, withoutReason.Status);
        Assert.Equal(CancellationActor.Customer, withoutReason.CancelledBy);
        Assert.Null(withoutReason.ReasonCode);
        Assert.Equal(cancelledAt, withoutReason.CancelledAt);

        var withReason = NewFulfillment();
        withReason.CancelByCustomer(FulfillmentReasonCode.OrderedByMistake, note: null, cancelledAt);
        Assert.Equal(FulfillmentReasonCode.OrderedByMistake, withReason.ReasonCode);

        Assert.Throws<OrderNoLongerCancellableException>(() =>
            withReason.CancelByCustomer(reasonCode: null, note: null, PlacedAt.AddMinutes(2)));

        var accepted = AcceptedFulfillment();
        Assert.Throws<OrderNoLongerCancellableException>(() =>
            accepted.CancelByCustomer(reasonCode: null, note: null, PlacedAt.AddMinutes(2)));
        Assert.Equal(OrderFulfillmentStatus.Accepted, accepted.Status);
        Assert.Null(accepted.CancelledBy);
    }

    // Design §4 test 11 (D13): a code is valid only for its own action.
    [Theory]
    [InlineData(FulfillmentReasonCode.KitchenIssue, true)]
    [InlineData(FulfillmentReasonCode.ChangedMind, true)]
    [InlineData(FulfillmentReasonCode.SuspectedFraud, true)]
    [InlineData(FulfillmentReasonCode.AcceptanceTimeout, true)]
    [InlineData(FulfillmentReasonCode.ItemsUnavailable, false)]
    [InlineData(FulfillmentReasonCode.RestaurantBusy, false)]
    [InlineData(FulfillmentReasonCode.RestaurantClosing, false)]
    [InlineData(FulfillmentReasonCode.CustomerRequested, true)]
    public void Reason_code_must_belong_to_its_action(FulfillmentReasonCode code, bool refusedForReject)
    {
        var rejecting = NewFulfillment();
        if (refusedForReject)
        {
            Assert.Throws<ReasonCodeNotAllowedException>(() =>
                rejecting.Reject(RestaurantId, code, note: null, PlacedAt.AddMinutes(1)));
            Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, rejecting.Status);
        }
        else
        {
            rejecting.Reject(RestaurantId, code, note: null, PlacedAt.AddMinutes(1));
            Assert.Equal(code, rejecting.ReasonCode);
        }

        // None of these is a customer cancellation code (ChangedMind and OrderedByMistake are; see below).
        if (code is not FulfillmentReasonCode.ChangedMind)
        {
            var cancelling = NewFulfillment();
            Assert.Throws<ReasonCodeNotAllowedException>(() =>
                cancelling.CancelByCustomer(code, note: null, PlacedAt.AddMinutes(1)));
            Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, cancelling.Status);
        }
    }

    // Design §4 test 11 (D13).
    [Fact]
    public void Other_reason_requires_note()
    {
        var rejecting = NewFulfillment();
        Assert.Throws<ReasonNoteRequiredException>(() =>
            rejecting.Reject(RestaurantId, FulfillmentReasonCode.Other, note: null, PlacedAt.AddMinutes(1)));
        Assert.Throws<ReasonNoteRequiredException>(() =>
            rejecting.Reject(RestaurantId, FulfillmentReasonCode.Other, "   ", PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, rejecting.Status);

        var cancelling = NewFulfillment();
        Assert.Throws<ReasonNoteRequiredException>(() =>
            cancelling.CancelByCustomer(FulfillmentReasonCode.Other, note: null, PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, cancelling.Status);

        rejecting.Reject(RestaurantId, FulfillmentReasonCode.Other, "Oven broke", PlacedAt.AddMinutes(1));
        Assert.Equal("Oven broke", rejecting.ReasonNote);

        cancelling.CancelByCustomer(FulfillmentReasonCode.Other, "Wrong address", PlacedAt.AddMinutes(1));
        Assert.Equal("Wrong address", cancelling.ReasonNote);
    }

    // Design §4 test 11 (D13): the note is capped at 500 characters.
    [Fact]
    public void Note_longer_than_500_throws()
    {
        var tooLong = new string('x', 501);

        var rejecting = NewFulfillment();
        Assert.Throws<ReasonNoteTooLongException>(() =>
            rejecting.Reject(RestaurantId, FulfillmentReasonCode.Other, tooLong, PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, rejecting.Status);

        var cancelling = NewFulfillment();
        Assert.Throws<ReasonNoteTooLongException>(() =>
            cancelling.CancelByCustomer(FulfillmentReasonCode.ChangedMind, tooLong, PlacedAt.AddMinutes(1)));
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, cancelling.Status);

        rejecting.Reject(RestaurantId, FulfillmentReasonCode.Other, new string('x', 500), PlacedAt.AddMinutes(1));
        Assert.Equal(500, rejecting.ReasonNote!.Length);
    }

    // Design §4 test 7 (D7): who may cancel in which fulfillment state.
    [Theory]
    [InlineData(CancellationActor.Customer, OrderFulfillmentStatus.AwaitingRestaurant, true)]
    [InlineData(CancellationActor.Customer, OrderFulfillmentStatus.Accepted, false)]
    [InlineData(CancellationActor.Customer, OrderFulfillmentStatus.ReadyForPickup, false)]
    [InlineData(CancellationActor.Restaurant, OrderFulfillmentStatus.AwaitingRestaurant, false)]
    [InlineData(CancellationActor.Restaurant, OrderFulfillmentStatus.Accepted, true)]
    [InlineData(CancellationActor.Restaurant, OrderFulfillmentStatus.Preparing, true)]
    [InlineData(CancellationActor.Restaurant, OrderFulfillmentStatus.ReadyForPickup, true)]
    [InlineData(CancellationActor.Restaurant, OrderFulfillmentStatus.HandedOver, false)]
    [InlineData(CancellationActor.Admin, OrderFulfillmentStatus.AwaitingRestaurant, true)]
    [InlineData(CancellationActor.Admin, OrderFulfillmentStatus.Accepted, true)]
    [InlineData(CancellationActor.Admin, OrderFulfillmentStatus.Preparing, true)]
    [InlineData(CancellationActor.Admin, OrderFulfillmentStatus.ReadyForPickup, true)]
    [InlineData(CancellationActor.Admin, OrderFulfillmentStatus.HandedOver, false)]
    [InlineData(CancellationActor.Admin, OrderFulfillmentStatus.Rejected, false)]
    [InlineData(CancellationActor.Admin, OrderFulfillmentStatus.Cancelled, false)]
    public void Cancel_matrix_allows_only_permitted_actor_and_state_pairs(
        CancellationActor actor,
        OrderFulfillmentStatus state,
        bool allowed)
    {
        var fulfillment = FulfillmentIn(state);
        var cancelledAt = PlacedAt.AddMinutes(20);
        Action cancel = actor switch
        {
            CancellationActor.Customer => () =>
                fulfillment.CancelByCustomer(FulfillmentReasonCode.ChangedMind, note: null, cancelledAt),
            CancellationActor.Restaurant => () =>
                fulfillment.CancelByRestaurant(RestaurantId, FulfillmentReasonCode.KitchenIssue, note: null, cancelledAt),
            _ => () => fulfillment.CancelByAdmin(FulfillmentReasonCode.RestaurantRequested, note: null, cancelledAt)
        };

        if (!allowed)
        {
            var exception = Record.Exception(cancel);
            Assert.True(
                exception is OrderNoLongerCancellableException or InvalidOrderFulfillmentStatusTransitionException,
                $"Expected a refusal, got {exception?.GetType().Name ?? "none"}.");
            Assert.Equal(state, fulfillment.Status);
            return;
        }

        cancel();

        Assert.Equal(OrderFulfillmentStatus.Cancelled, fulfillment.Status);
        Assert.Equal(actor, fulfillment.CancelledBy);
        Assert.Equal(cancelledAt, fulfillment.CancelledAt);
        Assert.NotNull(fulfillment.ReasonCode);
    }

    // D7: nobody cancels once the food is with the agent; that is a delivery failure (D8).
    [Fact]
    public void Cancel_after_hand_over_is_no_longer_cancellable()
    {
        var restaurant = FulfillmentIn(OrderFulfillmentStatus.HandedOver);
        Assert.Throws<OrderNoLongerCancellableException>(() =>
            restaurant.CancelByRestaurant(RestaurantId, FulfillmentReasonCode.KitchenIssue, null, PlacedAt.AddMinutes(20)));

        var admin = FulfillmentIn(OrderFulfillmentStatus.HandedOver);
        Assert.Throws<OrderNoLongerCancellableException>(() =>
            admin.CancelByAdmin(FulfillmentReasonCode.CustomerRequested, null, PlacedAt.AddMinutes(20)));
    }

    // D13: restaurant and Admin cancellations each require a code from their own list.
    [Theory]
    [InlineData(FulfillmentReasonCode.ItemsUnavailable, true, false)]
    [InlineData(FulfillmentReasonCode.KitchenIssue, true, false)]
    [InlineData(FulfillmentReasonCode.RestaurantBusy, false, false)]
    [InlineData(FulfillmentReasonCode.CustomerRequested, false, true)]
    [InlineData(FulfillmentReasonCode.RestaurantRequested, false, true)]
    [InlineData(FulfillmentReasonCode.RestaurantUnresponsive, false, true)]
    [InlineData(FulfillmentReasonCode.NoDeliveryAgentAvailable, false, true)]
    [InlineData(FulfillmentReasonCode.SuspectedFraud, false, true)]
    [InlineData(FulfillmentReasonCode.ChangedMind, false, false)]
    [InlineData(FulfillmentReasonCode.AcceptanceTimeout, false, false)]
    public void Restaurant_and_admin_cancel_accept_only_their_own_reason_codes(
        FulfillmentReasonCode code,
        bool restaurantAllowed,
        bool adminAllowed)
    {
        var byRestaurant = AcceptedFulfillment();
        var byAdmin = AcceptedFulfillment();
        var at = PlacedAt.AddMinutes(5);

        var restaurantError = Record.Exception(() => byRestaurant.CancelByRestaurant(RestaurantId, code, null, at));
        var adminError = Record.Exception(() => byAdmin.CancelByAdmin(code, null, at));

        Assert.Equal(restaurantAllowed, restaurantError is null);
        Assert.Equal(adminAllowed, adminError is null);
        if (!restaurantAllowed)
        {
            Assert.IsType<ReasonCodeNotAllowedException>(restaurantError);
        }

        if (!adminAllowed)
        {
            Assert.IsType<ReasonCodeNotAllowedException>(adminError);
        }
    }

    [Fact]
    public void Restaurant_and_admin_cancel_require_a_reason_code_and_restaurant_must_own_the_order()
    {
        var fulfillment = AcceptedFulfillment();
        var at = PlacedAt.AddMinutes(5);

        Assert.Throws<ReasonCodeRequiredException>(() => fulfillment.CancelByRestaurant(RestaurantId, null, null, at));
        Assert.Throws<ReasonCodeRequiredException>(() => fulfillment.CancelByAdmin(null, null, at));
        Assert.Throws<OrderFulfillmentRestaurantMismatchException>(() =>
            fulfillment.CancelByRestaurant(RestaurantId + 1, FulfillmentReasonCode.KitchenIssue, null, at));
        Assert.Throws<ReasonNoteRequiredException>(() =>
            fulfillment.CancelByAdmin(FulfillmentReasonCode.Other, null, at));
        Assert.Equal(OrderFulfillmentStatus.Accepted, fulfillment.Status);

        fulfillment.CancelByAdmin(FulfillmentReasonCode.Other, "  Duplicate order  ", at);
        Assert.Equal("Duplicate order", fulfillment.ReasonNote);
    }

    public static TheoryData<OrderFulfillmentStatus, string> TerminalStateTransitions()
    {
        var data = new TheoryData<OrderFulfillmentStatus, string>();
        foreach (var terminal in new[]
                 {
                     OrderFulfillmentStatus.HandedOver,
                     OrderFulfillmentStatus.Rejected,
                     OrderFulfillmentStatus.Cancelled
                 })
        {
            foreach (var transition in Transitions.Keys)
            {
                data.Add(terminal, transition);
            }
        }

        return data;
    }

    // Design §4 test 8 (D2, BR-FUL-007): terminal states are immutable, whoever asks and whatever they ask for.
    [Theory]
    [MemberData(nameof(TerminalStateTransitions))]
    public void Every_transition_from_a_terminal_state_throws(OrderFulfillmentStatus terminal, string transition)
    {
        var fulfillment = FulfillmentIn(terminal);
        var reasonCode = fulfillment.ReasonCode;
        var cancelledBy = fulfillment.CancelledBy;

        var exception = Record.Exception(() => Transitions[transition](fulfillment, PlacedAt.AddMinutes(30)));

        Assert.True(
            exception is InvalidOrderFulfillmentStatusTransitionException or OrderNoLongerCancellableException,
            $"{transition} from {terminal}: expected a refusal, got {exception?.GetType().Name ?? "none"}.");
        Assert.Equal(terminal, fulfillment.Status);
        Assert.Equal(reasonCode, fulfillment.ReasonCode);
        Assert.Equal(cancelledBy, fulfillment.CancelledBy);
    }

    // Keeps test 8 exhaustive: a new public transition on OrderFulfillment must join the table above.
    [Fact]
    public void Terminal_state_theory_covers_every_public_transition()
    {
        var publicTransitions = typeof(OrderFulfillment)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(method => method.ReturnType == typeof(void) && !method.IsSpecialName)
            .Select(method => method.Name)
            .Order();

        Assert.Equal(publicTransitions, Transitions.Keys.Order());
    }

    // Every public transition, each called with arguments that would succeed from a state that allows it.
    private static readonly IReadOnlyDictionary<string, Action<OrderFulfillment, DateTime>> Transitions =
        new Dictionary<string, Action<OrderFulfillment, DateTime>>
        {
            ["Accept"] = (f, at) => f.Accept(RestaurantId, at),
            ["StartPreparing"] = (f, at) => f.StartPreparing(RestaurantId, at),
            ["MarkReady"] = (f, at) => f.MarkReady(RestaurantId, at),
            ["HandOver"] = (f, at) => f.HandOver(RestaurantId, at),
            ["Reject"] = (f, at) => f.Reject(RestaurantId, FulfillmentReasonCode.RestaurantBusy, null, at),
            ["CancelByCustomer"] = (f, at) => f.CancelByCustomer(FulfillmentReasonCode.ChangedMind, null, at),
            ["CancelByRestaurant"] = (f, at) =>
                f.CancelByRestaurant(RestaurantId, FulfillmentReasonCode.KitchenIssue, null, at),
            ["CancelByAdmin"] = (f, at) => f.CancelByAdmin(FulfillmentReasonCode.CustomerRequested, null, at)
        };

    private static OrderFulfillment FulfillmentIn(OrderFulfillmentStatus state)
    {
        var fulfillment = NewFulfillment();
        switch (state)
        {
            case OrderFulfillmentStatus.AwaitingRestaurant:
                return fulfillment;
            case OrderFulfillmentStatus.Rejected:
                fulfillment.Reject(RestaurantId, FulfillmentReasonCode.RestaurantBusy, null, PlacedAt.AddMinutes(1));
                return fulfillment;
            case OrderFulfillmentStatus.Cancelled:
                fulfillment.CancelByCustomer(null, null, PlacedAt.AddMinutes(1));
                return fulfillment;
        }

        fulfillment.Accept(RestaurantId, PlacedAt.AddMinutes(1));
        if (state == OrderFulfillmentStatus.Accepted)
        {
            return fulfillment;
        }

        fulfillment.StartPreparing(RestaurantId, PlacedAt.AddMinutes(2));
        if (state == OrderFulfillmentStatus.Preparing)
        {
            return fulfillment;
        }

        fulfillment.MarkReady(RestaurantId, PlacedAt.AddMinutes(3));
        if (state == OrderFulfillmentStatus.ReadyForPickup)
        {
            return fulfillment;
        }

        fulfillment.HandOver(RestaurantId, PlacedAt.AddMinutes(4));
        return fulfillment;
    }

    private static OrderFulfillment NewFulfillment()
    {
        return new OrderFulfillment(OrderId, RestaurantId, PlacedAt, AcceptanceWindow);
    }

    private static OrderFulfillment AcceptedFulfillment()
    {
        var fulfillment = NewFulfillment();
        fulfillment.Accept(RestaurantId, PlacedAt.AddMinutes(1));
        return fulfillment;
    }
}
