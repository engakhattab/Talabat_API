using Talabat.Application.Common.Results;
using Talabat.Application.DeliveryAgents.GetPendingDeliveries;
using Talabat.Application.Tests.TestDoubles;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Tests.Domain.DeliveryAgents;

public sealed class GetPendingDeliveriesHandlerTests
{
    private static readonly DeliveryAddressSnapshot Address = new("Street", "City", "1", null);
    private static readonly DateTime Now = new(2026, 7, 21, 12, 0, 0, DateTimeKind.Utc);
    private const int AgentId = 1;

    [Fact]
    public async Task Handle_GetPendingDeliveries_WhenPendingExist_ShouldReturnList()
    {
        var delivery1 = CreatePendingDelivery(1);
        var delivery2 = CreatePendingDelivery(2);
        var handler = CreateHandler(delivery1, delivery2);

        var result = await handler.Handle(new GetPendingDeliveriesQuery(AgentId));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(2, result.Value.Count);
    }

    [Fact]
    public async Task Handle_GetPendingDeliveries_WhenNonePending_ShouldReturnEmptyList()
    {
        var handler = CreateHandler();

        var result = await handler.Handle(new GetPendingDeliveriesQuery(AgentId));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task Handle_GetPendingDeliveries_DtoExposesNoPiiFields()
    {
        var delivery = CreatePendingDelivery(1);
        var handler = CreateHandler(delivery);

        var result = await handler.Handle(new GetPendingDeliveriesQuery(AgentId));

        Assert.True(result.IsSuccess);
        var dto = result.Value!.Single();
        Assert.Equal(1, dto.Id);
        Assert.Equal(1, dto.OrderId);
        Assert.Equal(1, dto.RestaurantId);
        Assert.Equal(DeliveryStatus.PendingAssignment, dto.Status);
        Assert.Equal("Test Restaurant", dto.RestaurantName);
        Assert.Equal("Street", dto.PickupStreet);
        Assert.Equal("City", dto.PickupCity);
        Assert.Equal(Now, dto.CreatedAt);

        var dtoType = typeof(PendingDeliveryDto);
        Assert.Null(dtoType.GetProperty("CustomerId"));
        Assert.Null(dtoType.GetProperty("CustomerPhoneNumber"));
        Assert.Null(dtoType.GetProperty("City"));
        Assert.Null(dtoType.GetProperty("Street"));
        Assert.Null(dtoType.GetProperty("BuildingNumber"));
        Assert.Null(dtoType.GetProperty("Floor"));
    }

    private static Delivery CreatePendingDelivery(int id)
    {
        var delivery = new Delivery(1, 1, 1, "Test Restaurant", Address, Address, Now);
        TestIds.SetId(delivery, id);
        return delivery;
    }

    private static GetPendingDeliveriesHandler CreateHandler(params Delivery[] deliveries)
    {
        var deliveryRepository = new FakeDeliveryRepository();
        foreach (var delivery in deliveries)
        {
            deliveryRepository.Deliveries.Add(delivery);
        }

        // A delivery exists only for an accepted order (design D3).
        var fulfillment = new Talabat.Domain.Aggregates.RestaurantOperations.OrderFulfillment(1, 1, Now, TimeSpan.FromMinutes(10));
        fulfillment.Accept(1, Now);
        var fulfillmentRepository = new FakeOrderFulfillmentRepository();
        fulfillmentRepository.Fulfillments.Add(fulfillment);

        // The stored order behind the deliveries (Phase 6b B2 reads its total and dishes).
        var orderRepository = new FakeOrderRepository();
        orderRepository.Orders.Add(TestData.CreateOrder(1));

        return new GetPendingDeliveriesHandler(deliveryRepository, fulfillmentRepository, orderRepository);
    }
}
