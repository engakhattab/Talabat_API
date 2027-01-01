using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.DomainServices.StuckOrders;

namespace Talabat.Domain.Tests.StuckOrders;

/// <summary>
/// P8-T4a, spec 014 "Stuck Orders and Handling": which orders need a person, since when they have waited and when they
/// became stuck.
/// </summary>
public sealed class StuckOrderDomainServiceTests
{
    private const int OrderId = 7;

    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private static readonly StuckOrderDomainService Service = new(new StuckOrderLimits());

    /// <summary>
    /// One order per problem, with the minutes after 19:00 at which its step started and at which it becomes stuck.
    /// </summary>
    public static TheoryData<StuckOrderProblem, int, int> Problems() => new()
    {
        // Waiting since it was placed, stuck at the Acceptance Deadline.
        { StuckOrderProblem.KitchenNotAnswering, 0, 10 },
        { StuckOrderProblem.KitchenSlow, 1, 1 + 30 },
        { StuckOrderProblem.NoAgent, 20, 20 + 5 },
        { StuckOrderProblem.AgentNotArrived, 10, 10 + 15 },
        { StuckOrderProblem.FoodNotPickedUp, 20, 20 + 10 },
        { StuckOrderProblem.DropOffLate, 22, 22 + 45 },
        { StuckOrderProblem.DeliveryFailed, 40, 40 }
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void An_order_is_not_stuck_one_tick_before_its_moment(StuckOrderProblem problem, int since, int began)
    {
        _ = since;

        Assert.Null(Service.Find(OrderWith(problem), At(began).AddTicks(-1)));
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public void An_order_is_stuck_at_its_moment(StuckOrderProblem problem, int since, int began)
    {
        AssertStuck(OrderWith(problem), At(began), problem, since, began);
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public void An_order_stays_stuck_after_its_moment_and_keeps_its_times(
        StuckOrderProblem problem, int since, int began)
    {
        AssertStuck(OrderWith(problem), At(began).AddDays(1), problem, since, began);
    }

    /// <summary>The 17 pairs the lifecycle reaches, as in <c>CustomerOrderStatusMapperTests</c>.</summary>
    [Theory]
    [InlineData(OrderFulfillmentStatus.AwaitingRestaurant, null, StuckOrderProblem.KitchenNotAnswering)]
    [InlineData(OrderFulfillmentStatus.Accepted, DeliveryStatus.PendingAssignment, StuckOrderProblem.KitchenSlow)]
    [InlineData(OrderFulfillmentStatus.Accepted, DeliveryStatus.Assigned, StuckOrderProblem.KitchenSlow)]
    [InlineData(OrderFulfillmentStatus.Accepted, DeliveryStatus.ArrivedAtRestaurant, StuckOrderProblem.KitchenSlow)]
    [InlineData(OrderFulfillmentStatus.Preparing, DeliveryStatus.PendingAssignment, StuckOrderProblem.KitchenSlow)]
    [InlineData(OrderFulfillmentStatus.Preparing, DeliveryStatus.Assigned, StuckOrderProblem.KitchenSlow)]
    [InlineData(OrderFulfillmentStatus.Preparing, DeliveryStatus.ArrivedAtRestaurant, StuckOrderProblem.KitchenSlow)]
    [InlineData(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.PendingAssignment, StuckOrderProblem.NoAgent)]
    [InlineData(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned, StuckOrderProblem.AgentNotArrived)]
    [InlineData(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant, StuckOrderProblem.FoodNotPickedUp)]
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.PickedUp, StuckOrderProblem.DropOffLate)]
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.OutForDelivery, StuckOrderProblem.DropOffLate)]
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.Delivered, null)]
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.Failed, StuckOrderProblem.DeliveryFailed)]
    [InlineData(OrderFulfillmentStatus.Rejected, null, null)]
    [InlineData(OrderFulfillmentStatus.Cancelled, null, null)]
    [InlineData(OrderFulfillmentStatus.Cancelled, DeliveryStatus.Cancelled, null)]
    public void Every_reachable_pair_has_its_problem_or_none(
        OrderFulfillmentStatus fulfillment, DeliveryStatus? delivery, StuckOrderProblem? expected)
    {
        var found = Service.Find(Order(fulfillment, delivery), At(0).AddDays(1));

        Assert.Equal(expected, found?.Problem);
    }

    // The answer is one StuckOrder or none, so two problems can't be said. What is left to prove is that every pair gets
    // an answer, also one no lifecycle allows.
    [Fact]
    public void Every_fulfillment_and_delivery_pair_gets_an_answer()
    {
        Assert.Equal(63, EveryPair.Count);
        Assert.All(EveryPair, pair =>
            Assert.Null(Record.Exception(() => Service.Find(Order(pair.Fulfillment, pair.Delivery), At(0).AddDays(1)))));
    }

    // An unanswered order needs only the two times that every order has.
    [Fact]
    public void An_order_without_the_time_its_step_started_has_no_problem()
    {
        Assert.All(EveryPair.Where(pair => pair.Fulfillment != OrderFulfillmentStatus.AwaitingRestaurant), pair =>
        {
            var order = new StuckOrderFacts
            {
                OrderId = OrderId,
                Fulfillment = pair.Fulfillment,
                Delivery = pair.Delivery,
                PlacedAt = At(0),
                AcceptanceDeadline = At(10)
            };

            Assert.Null(Service.Find(order, At(0).AddDays(1)));
        });
    }

    [Fact]
    public void An_agent_who_waited_at_the_kitchen_is_counted_from_the_food_being_ready()
    {
        var order = Order(
            OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant,
            ready: 40, claimed: 2, arrived: 4);

        // 15 minutes after the claim the agent is already at the kitchen, so nothing is wrong with them.
        Assert.Null(Service.Find(order, At(17)));
        AssertStuck(order, At(50), StuckOrderProblem.FoodNotPickedUp, since: 40, began: 40 + 10);
    }

    [Fact]
    public void An_agent_who_arrived_after_the_food_was_ready_is_counted_from_their_arrival()
    {
        var order = Order(
            OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant, ready: 20, arrived: 33);

        Assert.Null(Service.Find(order, At(30)));
        AssertStuck(order, At(43), StuckOrderProblem.FoodNotPickedUp, since: 33, began: 33 + 10);
    }

    // Stuck orders are listed by when they became stuck, so one can't have become stuck before the food was ready.
    [Fact]
    public void An_agent_who_claimed_long_ago_and_is_not_there_is_stuck_from_the_food_being_ready()
    {
        var order = Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned, ready: 40, claimed: 2);

        Assert.Null(Service.Find(order, At(40).AddTicks(-1)));
        AssertStuck(order, At(40), StuckOrderProblem.AgentNotArrived, since: 2, began: 40);
    }

    [Theory]
    [InlineData(null, 20)] // Never released.
    [InlineData(12, 20)] // Released before the food was ready.
    [InlineData(33, 33)] // Released after it.
    public void No_agent_is_counted_from_ready_or_from_a_later_release(int? released, int since)
    {
        var order = Order(
            OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.PendingAssignment, ready: 20, released: released);

        Assert.Null(Service.Find(order, At(since + 5).AddTicks(-1)));
        AssertStuck(order, At(since + 5), StuckOrderProblem.NoAgent, since, began: since + 5);
    }

    /// <summary>Every limit set to 50 minutes, one at a time: the moment moves with it.</summary>
    [Theory]
    [InlineData(StuckOrderProblem.KitchenSlow, 1 + 50)]
    [InlineData(StuckOrderProblem.NoAgent, 20 + 50)]
    [InlineData(StuckOrderProblem.AgentNotArrived, 10 + 50)]
    [InlineData(StuckOrderProblem.FoodNotPickedUp, 20 + 50)]
    [InlineData(StuckOrderProblem.DropOffLate, 22 + 50)]
    public void A_changed_limit_changes_the_result(StuckOrderProblem problem, int began)
    {
        var changed = TimeSpan.FromMinutes(50);
        var limits = problem switch
        {
            StuckOrderProblem.KitchenSlow => new StuckOrderLimits { KitchenSlow = changed },
            StuckOrderProblem.NoAgent => new StuckOrderLimits { NoAgent = changed },
            StuckOrderProblem.AgentNotArrived => new StuckOrderLimits { AgentNotArrived = changed },
            StuckOrderProblem.FoodNotPickedUp => new StuckOrderLimits { FoodNotPickedUp = changed },
            StuckOrderProblem.DropOffLate => new StuckOrderLimits { DropOffLate = changed },
            _ => throw new ArgumentOutOfRangeException(nameof(problem))
        };
        var service = new StuckOrderDomainService(limits);

        Assert.Null(service.Find(OrderWith(problem), At(began).AddTicks(-1)));
        Assert.Equal(At(began), service.Find(OrderWith(problem), At(began))?.BeganAt);
    }

    [Fact]
    public void A_limit_with_a_part_of_a_second_counts_exactly()
    {
        var service = new StuckOrderDomainService(
            new StuckOrderLimits { NoAgent = TimeSpan.FromMilliseconds(1500) });
        var order = OrderWith(StuckOrderProblem.NoAgent);
        var moment = At(20).AddMilliseconds(1500);

        Assert.Null(service.Find(order, moment.AddTicks(-1)));
        Assert.Equal(moment, service.Find(order, moment)?.BeganAt);
    }

    // P8-T5b: a Resolution settles a failure, whether or not the drop-off was late before it.
    [Theory]
    [InlineData(40)]
    [InlineData(70)] // Picked up at 22, so it was late from 67.
    public void A_resolved_failure_has_no_problem(int failed)
    {
        var order = Order(
            OrderFulfillmentStatus.HandedOver, DeliveryStatus.Failed, failed: failed, resolved: failed + 1);

        Assert.Null(Service.Find(order, At(100)));
    }

    // P8-T4b: Handling is counted from the moment the order has been stuck without a break.

    [Theory]
    [MemberData(nameof(Problems))]
    public void An_order_with_no_older_problem_has_been_stuck_since_this_one_began(
        StuckOrderProblem problem, int since, int began)
    {
        _ = since;

        Assert.Equal(At(began), Service.Find(OrderWith(problem), At(100))?.StuckSince);
    }

    /// <summary>
    /// Accepted at 1, so a slow kitchen begins at 31. An agent who is not there when the food is ready, and whose claim
    /// is 15 minutes old by then, is stuck from that very moment.
    /// </summary>
    [Theory]
    [InlineData(40, 2, 31)]
    [InlineData(31, 2, 31)] // Ready as the kitchen becomes slow.
    [InlineData(30, 2, 30)] // Ready before it did.
    [InlineData(40, 25, 31)] // The claim limit ends as the food is ready.
    [InlineData(40, 26, 41)] // It ends after, so there is a gap.
    public void An_agent_who_is_not_there_carries_on_from_a_slow_kitchen(int ready, int claimed, int stuckSince)
    {
        var order = Order(
            OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned, ready: ready, claimed: claimed);

        Assert.Equal(At(stuckSince), Service.Find(order, At(100))?.StuckSince);
    }

    /// <summary>Picked up at 22, so a drop-off is late from 67.</summary>
    [Theory]
    [InlineData(70, 67)]
    [InlineData(67, 67)] // Failed as the drop-off becomes late.
    [InlineData(66, 66)] // Failed before it did.
    public void A_failed_delivery_carries_on_from_a_late_drop_off(int failed, int stuckSince)
    {
        var order = Order(OrderFulfillmentStatus.HandedOver, DeliveryStatus.Failed, failed: failed);

        Assert.Equal(At(stuckSince), Service.Find(order, At(100))?.StuckSince);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)] // The step that made the order stuck.
    [InlineData(1, true)]
    public void Only_a_step_made_while_the_order_was_stuck_counts(int ticks, bool handled)
    {
        var lastStepAt = At(31).AddTicks(ticks);

        Assert.Equal(handled, StuckSinceMinute(31).IsHandledAt(At(32), lastStepAt));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    public void Handling_ends_15_minutes_after_the_step(int ticks, bool handled)
    {
        var now = At(35 + 15).AddTicks(ticks);

        Assert.Equal(handled, StuckSinceMinute(31).IsHandledAt(now, lastStepAt: At(35)));
    }

    // Admin 1 is Handling it.
    [Theory]
    [InlineData(1, null, true)] // Their own order again.
    [InlineData(2, null, false)]
    [InlineData(2, 1, true)]
    [InlineData(2, 3, false)] // Taken over from an Admin who does not have it any more.
    [InlineData(2, 2, false)]
    public void Someone_elses_order_is_taken_only_by_naming_who_has_it(int adminId, int? takeOverFromId, bool taken)
    {
        Assert.Equal(taken, new HandlingAdmin(1, "Nadia Adel").CanBeTakenBy(adminId, takeOverFromId));
    }

    // Stuck since before its problem began, as with an agent who is not there after a slow kitchen.
    private static StuckOrder StuckSinceMinute(int minute) => new()
    {
        OrderId = OrderId,
        Problem = StuckOrderProblem.AgentNotArrived,
        WaitingSince = At(2),
        BeganAt = At(40),
        StuckSince = At(minute)
    };

    private static readonly IReadOnlyList<(OrderFulfillmentStatus Fulfillment, DeliveryStatus? Delivery)> EveryPair = (
        from fulfillment in Enum.GetValues<OrderFulfillmentStatus>()
        from delivery in Enum.GetValues<DeliveryStatus>().Cast<DeliveryStatus?>().Prepend(null)
        select (fulfillment, delivery)).ToList();

    private static StuckOrderFacts OrderWith(StuckOrderProblem problem) => problem switch
    {
        StuckOrderProblem.KitchenNotAnswering => Order(OrderFulfillmentStatus.AwaitingRestaurant, null),
        StuckOrderProblem.KitchenSlow => Order(OrderFulfillmentStatus.Preparing, DeliveryStatus.Assigned),
        StuckOrderProblem.NoAgent => Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.PendingAssignment),
        // Claimed late enough that the limit, and not the food being ready, decides the moment.
        StuckOrderProblem.AgentNotArrived =>
            Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned, claimed: 10),
        StuckOrderProblem.FoodNotPickedUp =>
            Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant),
        StuckOrderProblem.DropOffLate => Order(OrderFulfillmentStatus.HandedOver, DeliveryStatus.OutForDelivery),
        StuckOrderProblem.DeliveryFailed => Order(OrderFulfillmentStatus.HandedOver, DeliveryStatus.Failed),
        _ => throw new ArgumentOutOfRangeException(nameof(problem))
    };

    // Minutes after 19:00. Every time is filled in, so only the two statuses and the clock decide.
    private static StuckOrderFacts Order(
        OrderFulfillmentStatus fulfillment,
        DeliveryStatus? delivery,
        int ready = 20,
        int? released = null,
        int claimed = 2,
        int arrived = 4,
        int failed = 40,
        int? resolved = null) => new()
    {
        OrderId = OrderId,
        Fulfillment = fulfillment,
        Delivery = delivery,
        PlacedAt = At(0),
        AcceptanceDeadline = At(10),
        AcceptedAt = At(1),
        ReadyAt = At(ready),
        LastReleasedAt = released is { } minute ? At(minute) : null,
        AssignedAt = At(claimed),
        ArrivedAtRestaurantAt = At(arrived),
        PickedUpAt = At(22),
        FailedAt = At(failed),
        ResolvedAt = resolved is { } settled ? At(settled) : null
    };

    private static void AssertStuck(
        StuckOrderFacts order, DateTime now, StuckOrderProblem problem, int since, int began)
    {
        var found = Service.Find(order, now);

        Assert.NotNull(found);
        Assert.Equal(
            (OrderId, problem, At(since), At(began)),
            (found.OrderId, found.Problem, found.WaitingSince, found.BeganAt));
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);
}
