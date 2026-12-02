using Talabat.Application.Ordering.Status;
using Talabat.Application.Tests.TestDoubles;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Tests.Ordering.Status;

/// <summary>
/// Design §4 test 25 (D9). Every fulfillment × delivery combination is enumerated: the reachable ones map,
/// all others throw.
/// </summary>
public sealed class CustomerOrderStatusMapperTests
{
    private const int OrderId = 300;
    private const int RestaurantId = 1;
    private const int AgentId = 42;

    [Theory]
    [InlineData(OrderFulfillmentStatus.AwaitingRestaurant, null, CustomerOrderStatus.Placed, false)]
    [InlineData(OrderFulfillmentStatus.Accepted, DeliveryStatus.PendingAssignment, CustomerOrderStatus.Accepted, false)]
    [InlineData(OrderFulfillmentStatus.Accepted, DeliveryStatus.Assigned, CustomerOrderStatus.Accepted, true)]
    [InlineData(OrderFulfillmentStatus.Accepted, DeliveryStatus.ArrivedAtRestaurant, CustomerOrderStatus.Accepted, true)]
    [InlineData(OrderFulfillmentStatus.Preparing, DeliveryStatus.PendingAssignment, CustomerOrderStatus.Preparing, false)]
    [InlineData(OrderFulfillmentStatus.Preparing, DeliveryStatus.Assigned, CustomerOrderStatus.Preparing, true)]
    [InlineData(OrderFulfillmentStatus.Preparing, DeliveryStatus.ArrivedAtRestaurant, CustomerOrderStatus.Preparing, true)]
    [InlineData(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.PendingAssignment, CustomerOrderStatus.ReadyForPickup, false)]
    [InlineData(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.Assigned, CustomerOrderStatus.ReadyForPickup, true)]
    [InlineData(OrderFulfillmentStatus.ReadyForPickup, DeliveryStatus.ArrivedAtRestaurant, CustomerOrderStatus.ReadyForPickup, true)]
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.PickedUp, CustomerOrderStatus.OnTheWay, true)]
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.OutForDelivery, CustomerOrderStatus.OnTheWay, true)]
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.Delivered, CustomerOrderStatus.Delivered, true)]
    // T7: the delivery failed after pickup; the fulfillment stays handed over (D8).
    [InlineData(OrderFulfillmentStatus.HandedOver, DeliveryStatus.Failed, CustomerOrderStatus.DeliveryFailed, true)]
    // T5: an order rejected or cancelled before acceptance never had a delivery (D3, D9).
    [InlineData(OrderFulfillmentStatus.Rejected, null, CustomerOrderStatus.Rejected, false)]
    [InlineData(OrderFulfillmentStatus.Cancelled, null, CustomerOrderStatus.Cancelled, false)]
    // T6: cancelling after acceptance cancels the delivery with it (D7, D9).
    [InlineData(OrderFulfillmentStatus.Cancelled, DeliveryStatus.Cancelled, CustomerOrderStatus.Cancelled, false)]
    public void Status_mapper_maps_every_reachable_combination(
        OrderFulfillmentStatus fulfillmentStatus,
        DeliveryStatus? deliveryStatus,
        CustomerOrderStatus expectedStatus,
        bool expectedDeliveryAgentAssigned)
    {
        var fulfillment = CreateFulfillment(fulfillmentStatus);
        var delivery = deliveryStatus is null ? null : CreateDelivery(deliveryStatus.Value);

        var progress = CustomerOrderStatusMapper.Map(fulfillment, delivery);

        Assert.Equal(expectedStatus, progress.Status);
        Assert.Equal(expectedDeliveryAgentAssigned, progress.DeliveryAgentAssigned);
    }

    // Design §4 test 25 (D9): a failed delivery shows its delivery-failure reason code; nobody cancelled it.
    [Fact]
    public void Delivery_failed_carries_the_failure_reason_code()
    {
        var fulfillment = CreateFulfillment(OrderFulfillmentStatus.HandedOver);
        var delivery = CreateDelivery(DeliveryStatus.Failed);

        var progress = CustomerOrderStatusMapper.Map(fulfillment, delivery);

        Assert.Equal(CustomerOrderStatus.DeliveryFailed, progress.Status);
        Assert.Equal(FulfillmentReasonCode.CustomerUnreachable, progress.ReasonCode);
        Assert.Null(progress.CancelledBy);
    }

    // Every fulfillment × delivery pair (including "no delivery") that the reachable theory above does not list is
    // a broken invariant (D9). Reading the reachable rows from that theory keeps a single source of truth.
    // Why they are impossible: a delivery exists only once the restaurant accepts, in the same transaction (D3);
    // food leaves only through the hand-over, which commits with the pickup (D5); rejection happens before any
    // delivery exists (D3); and cancelling an accepted order cancels its delivery too (D7).
    public static TheoryData<OrderFulfillmentStatus, DeliveryStatus?> ImpossibleCombinations()
    {
        var reachable = ReachableCombinations().ToHashSet();
        var data = new TheoryData<OrderFulfillmentStatus, DeliveryStatus?>();
        foreach (var fulfillment in Enum.GetValues<OrderFulfillmentStatus>())
        {
            foreach (var delivery in Enum.GetValues<DeliveryStatus>().Select(status => (DeliveryStatus?)status).Prepend(null))
            {
                if (!reachable.Contains((fulfillment, delivery)))
                {
                    data.Add(fulfillment, delivery);
                }
            }
        }

        return data;
    }

    // The two theories together cover the whole grid: 7 fulfillment states × (8 delivery states + none).
    [Fact]
    public void Status_mapper_tests_enumerate_every_combination()
    {
        var reachable = ReachableCombinations().ToList();

        Assert.Equal(17, reachable.Count);
        Assert.Equal(reachable.Count, reachable.Distinct().Count());
        Assert.Equal(7 * 9, reachable.Count + ImpossibleCombinations().Count());
    }

    private static IEnumerable<(OrderFulfillmentStatus, DeliveryStatus?)> ReachableCombinations() =>
        typeof(CustomerOrderStatusMapperTests)
            .GetMethod(nameof(Status_mapper_maps_every_reachable_combination))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(row => row.GetData(null!).Single())
            .Select(row => ((OrderFulfillmentStatus)row[0], (DeliveryStatus?)row[1]));

    [Theory]
    [MemberData(nameof(ImpossibleCombinations))]
    public void Status_mapper_rejects_impossible_combinations(
        OrderFulfillmentStatus fulfillmentStatus,
        DeliveryStatus? deliveryStatus)
    {
        var fulfillment = CreateFulfillment(fulfillmentStatus);
        var delivery = deliveryStatus is null ? null : CreateDelivery(deliveryStatus.Value);

        Assert.Throws<InvalidOperationException>(() => CustomerOrderStatusMapper.Map(fulfillment, delivery));
    }

    private static OrderFulfillment CreateFulfillment(OrderFulfillmentStatus status)
    {
        var fulfillment = new OrderFulfillment(OrderId, RestaurantId, TestData.UtcNow, TimeSpan.FromMinutes(10));

        return status switch
        {
            OrderFulfillmentStatus.AwaitingRestaurant => fulfillment,
            OrderFulfillmentStatus.Accepted => Accepted(fulfillment),
            OrderFulfillmentStatus.Preparing => Preparing(Accepted(fulfillment)),
            OrderFulfillmentStatus.ReadyForPickup => Ready(Accepted(fulfillment)),
            OrderFulfillmentStatus.HandedOver => HandedOver(Ready(Accepted(fulfillment))),
            OrderFulfillmentStatus.Rejected => Rejected(fulfillment),
            OrderFulfillmentStatus.Cancelled => CancelledByCustomer(fulfillment),
            _ => throw new NotSupportedException($"Arrange a {status} fulfillment once that transition exists.")
        };
    }

    private static Delivery CreateDelivery(DeliveryStatus status)
    {
        var address = new DeliveryAddressSnapshot("Street", "Cairo", "10");
        var delivery = new Delivery(OrderId, 1, RestaurantId, "Restaurant 1", address, address, TestData.UtcNow);

        return status switch
        {
            DeliveryStatus.PendingAssignment => delivery,
            DeliveryStatus.Assigned => Assigned(delivery),
            DeliveryStatus.ArrivedAtRestaurant => ArrivedAtRestaurant(Assigned(delivery)),
            DeliveryStatus.PickedUp => PickedUp(ArrivedAtRestaurant(Assigned(delivery))),
            DeliveryStatus.OutForDelivery => OutForDelivery(PickedUp(ArrivedAtRestaurant(Assigned(delivery)))),
            DeliveryStatus.Cancelled => Cancelled(delivery),
            DeliveryStatus.Failed => Failed(PickedUp(ArrivedAtRestaurant(Assigned(delivery)))),
            DeliveryStatus.Delivered => Delivered(OutForDelivery(PickedUp(ArrivedAtRestaurant(Assigned(delivery))))),
            _ => throw new NotSupportedException($"Arrange a {status} delivery when a test needs it.")
        };
    }

    private static Delivery Cancelled(Delivery delivery)
    {
        delivery.Cancel(TestData.UtcNow.AddMinutes(5));
        return delivery;
    }

    private static OrderFulfillment Rejected(OrderFulfillment fulfillment)
    {
        fulfillment.Reject(RestaurantId, FulfillmentReasonCode.RestaurantBusy, note: null, TestData.UtcNow.AddMinutes(1));
        return fulfillment;
    }

    private static OrderFulfillment CancelledByCustomer(OrderFulfillment fulfillment)
    {
        fulfillment.CancelByCustomer(reasonCode: null, note: null, TestData.UtcNow.AddMinutes(1));
        return fulfillment;
    }

    private static OrderFulfillment Accepted(OrderFulfillment fulfillment)
    {
        fulfillment.Accept(RestaurantId, TestData.UtcNow.AddMinutes(1));
        return fulfillment;
    }

    private static OrderFulfillment Preparing(OrderFulfillment fulfillment)
    {
        fulfillment.StartPreparing(RestaurantId, TestData.UtcNow.AddMinutes(2));
        return fulfillment;
    }

    private static OrderFulfillment Ready(OrderFulfillment fulfillment)
    {
        fulfillment.MarkReady(RestaurantId, TestData.UtcNow.AddMinutes(3));
        return fulfillment;
    }

    private static OrderFulfillment HandedOver(OrderFulfillment fulfillment)
    {
        fulfillment.HandOver(RestaurantId, TestData.UtcNow.AddMinutes(4));
        return fulfillment;
    }

    private static Delivery OutForDelivery(Delivery delivery)
    {
        delivery.MarkOutForDelivery(AgentId, TestData.UtcNow.AddMinutes(5));
        return delivery;
    }

    private static Delivery Failed(Delivery delivery)
    {
        new DeliveryAssignmentDomainService().FailDelivery(
            delivery, CreateBusyAgent(), FulfillmentReasonCode.CustomerUnreachable, note: null, TestData.UtcNow.AddMinutes(5));
        return delivery;
    }

    private static User CreateBusyAgent()
    {
        var agent = User.Register("agent@test.com", "agent@test.com", "Agent");
        TestIds.SetId(agent, AgentId);
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        agent.UpdateLocation(new GeoLocation(30.0m, 31.0m));
        agent.MarkBusy();
        return agent;
    }

    private static Delivery Delivered(Delivery delivery)
    {
        delivery.MarkDelivered(AgentId, TestData.UtcNow.AddMinutes(6));
        return delivery;
    }

    private static Delivery Assigned(Delivery delivery)
    {
        delivery.AssignAgent(AgentId, TestData.UtcNow.AddMinutes(2));
        return delivery;
    }

    private static Delivery ArrivedAtRestaurant(Delivery delivery)
    {
        delivery.MarkArrivedAtRestaurant(AgentId, TestData.UtcNow.AddMinutes(3));
        return delivery;
    }

    private static Delivery PickedUp(Delivery delivery)
    {
        delivery.MarkPickedUp(AgentId, TestData.UtcNow.AddMinutes(4));
        return delivery;
    }
}
