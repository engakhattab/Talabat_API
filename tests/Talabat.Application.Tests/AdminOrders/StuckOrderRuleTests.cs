using Talabat.Application.AdminOrders;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.Tests.AdminOrders;

/// <summary>P8-T4a, spec 014 "Stuck Orders and Handling": which orders need a person, and since when.</summary>
public sealed class StuckOrderRuleTests
{
    private const int OrderId = 7;

    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private static readonly StuckOrderRule Rule = new(new StuckOrderLimits());

    /// <summary>
    /// One order per problem, with the minute after 19:00 at which it becomes stuck: the time it is counted from
    /// (given here) plus the limit in the spec's table.
    /// </summary>
    public static TheoryData<StuckOrderProblem, int> Problems() => new()
    {
        { StuckOrderProblem.KitchenNotAnswering, 10 },
        { StuckOrderProblem.KitchenSlow, 1 + 30 },
        { StuckOrderProblem.NoAgent, 20 + 5 },
        { StuckOrderProblem.AgentNotArrived, 2 + 15 },
        { StuckOrderProblem.FoodNotPickedUp, 20 + 10 },
        { StuckOrderProblem.DropOffLate, 22 + 45 },
        { StuckOrderProblem.DeliveryFailed, 40 }
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void An_order_is_not_stuck_one_tick_before_its_moment(StuckOrderProblem problem, int minute)
    {
        Assert.Empty(Find(OrderWith(problem), At(minute).AddTicks(-1)));
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public void An_order_is_stuck_at_its_moment(StuckOrderProblem problem, int minute)
    {
        AssertStuck(OrderWith(problem), At(minute), problem, beganAt: minute);
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public void An_order_stays_stuck_after_its_moment_and_keeps_when_it_began(StuckOrderProblem problem, int minute)
    {
        AssertStuck(OrderWith(problem), At(minute).AddDays(1), problem, beganAt: minute);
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
        var found = Find(Order(fulfillment, delivery), At(0).AddDays(1));

        Assert.Equal(expected, found.SingleOrDefault()?.Problem);
    }

    [Fact]
    public void No_fulfillment_and_delivery_pair_has_two_problems()
    {
        var pairs = (
            from fulfillment in Enum.GetValues<OrderFulfillmentStatus>()
            from delivery in Enum.GetValues<DeliveryStatus>().Cast<DeliveryStatus?>().Prepend(null)
            select (fulfillment, delivery)).ToList();

        Assert.Equal(63, pairs.Count);
        Assert.All(pairs, pair => Assert.True(Find(Order(pair.fulfillment, pair.delivery), At(0).AddDays(1)).Count <= 1));
    }

    [Fact]
    public void An_agent_who_waited_at_the_kitchen_is_counted_from_the_food_being_ready()
    {
        var order = Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant, ready: 40, claimed: 2, arrived: 4);

        // 15 minutes after the claim the agent is already at the kitchen, so nothing is wrong with them.
        Assert.Empty(Find(order, At(17)));
        AssertStuck(order, At(50), StuckOrderProblem.FoodNotPickedUp, beganAt: 40 + 10);
    }

    [Fact]
    public void An_agent_who_arrived_after_the_food_was_ready_is_counted_from_their_arrival()
    {
        var order = Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant, ready: 20, arrived: 33);

        Assert.Empty(Find(order, At(30)));
        AssertStuck(order, At(43), StuckOrderProblem.FoodNotPickedUp, beganAt: 33 + 10);
    }

    [Fact]
    public void An_agent_who_claimed_long_ago_and_is_not_there_is_counted_from_the_claim_once_the_food_is_ready()
    {
        var order = Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned, ready: 40, claimed: 2);

        AssertStuck(order, At(40), StuckOrderProblem.AgentNotArrived, beganAt: 2 + 15);
    }

    [Theory]
    [InlineData(null, 20 + 5)] // Never released.
    [InlineData(12, 20 + 5)] // Released before the food was ready.
    [InlineData(33, 33 + 5)] // Released after it.
    public void No_agent_is_counted_from_ready_or_from_a_later_release(int? released, int minute)
    {
        var order = Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.PendingAssignment, ready: 20, released: released);

        Assert.Empty(Find(order, At(minute).AddTicks(-1)));
        AssertStuck(order, At(minute), StuckOrderProblem.NoAgent, beganAt: minute);
    }

    [Fact]
    public void A_changed_limit_changes_the_result()
    {
        var rule = new StuckOrderRule(new StuckOrderLimits { NoAgent = TimeSpan.FromMinutes(12) });
        var order = OrderWith(StuckOrderProblem.NoAgent);

        Assert.Empty(rule.Among(new[] { order }.AsQueryable(), At(31)));
        Assert.Equal(At(32), Assert.Single(rule.Among(new[] { order }.AsQueryable(), At(32))).BeganAt);
    }

    // SQL Server adds whole seconds only, so the rule must too, or the list and its tests would disagree.
    [Fact]
    public void A_limit_with_a_part_of_a_second_is_rounded_up_to_the_next_second()
    {
        var rule = new StuckOrderRule(new StuckOrderLimits { NoAgent = TimeSpan.FromMilliseconds(1500) });

        var found = rule.Among(new[] { OrderWith(StuckOrderProblem.NoAgent) }.AsQueryable(), At(21));

        Assert.Equal(At(20).AddSeconds(2), Assert.Single(found).BeganAt);
    }

    private static StuckOrderFacts OrderWith(StuckOrderProblem problem) => problem switch
    {
        StuckOrderProblem.KitchenNotAnswering => Order(OrderFulfillmentStatus.AwaitingRestaurant, null),
        StuckOrderProblem.KitchenSlow => Order(OrderFulfillmentStatus.Preparing, DeliveryStatus.Assigned),
        StuckOrderProblem.NoAgent => Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.PendingAssignment),
        StuckOrderProblem.AgentNotArrived => Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned),
        StuckOrderProblem.FoodNotPickedUp => Order(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant),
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
        int arrived = 4) => new()
    {
        OrderId = OrderId,
        Fulfillment = fulfillment,
        Delivery = delivery,
        AcceptanceDeadline = At(10),
        AcceptedAt = At(1),
        ReadyAt = At(ready),
        LastReleasedAt = released is { } minute ? At(minute) : null,
        AssignedAt = At(claimed),
        ArrivedAtRestaurantAt = At(arrived),
        PickedUpAt = At(22),
        FailedAt = At(40)
    };

    private static IReadOnlyList<StuckOrder> Find(StuckOrderFacts order, DateTime now) =>
        Rule.Among(new[] { order }.AsQueryable(), now).ToList();

    private static void AssertStuck(StuckOrderFacts order, DateTime now, StuckOrderProblem problem, int beganAt)
    {
        var found = Assert.Single(Find(order, now));
        Assert.Equal((OrderId, problem, At(beganAt)), (found.OrderId, found.Problem, found.BeganAt));
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);
}
