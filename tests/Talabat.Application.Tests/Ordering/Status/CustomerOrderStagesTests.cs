using Talabat.Application.Ordering.Status;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.Tests.Ordering.Status;

/// <summary>
/// P8-T3: the grid read backwards, from a customer status to the stored statuses, so a list can filter on it in SQL.
/// The reachable pairs are the rows of <see cref="CustomerOrderStatusMapperTests"/>.
/// </summary>
public sealed class CustomerOrderStagesTests
{
    [Fact]
    public void A_pair_is_in_the_stages_of_its_own_status_only_and_an_impossible_pair_in_none()
    {
        var reachable = typeof(CustomerOrderStatusMapperTests)
            .GetMethod(nameof(CustomerOrderStatusMapperTests.Status_mapper_maps_every_reachable_combination))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(attribute => attribute.GetData(null!).Single())
            .ToDictionary(
                row => ((OrderFulfillmentStatus)row[0], (DeliveryStatus?)row[1]),
                row => (CustomerOrderStatus)row[2]);
        var stages = Enum.GetValues<CustomerOrderStatus>()
            .ToDictionary(status => status, CustomerOrderStatusMapper.StagesOf);
        var deliveries = Enum.GetValues<DeliveryStatus>().Select(status => (DeliveryStatus?)status).Prepend(null).ToList();

        foreach (var fulfillment in Enum.GetValues<OrderFulfillmentStatus>())
        {
            foreach (var delivery in deliveries)
            {
                var foundIn = stages
                    .Where(entry => entry.Value.Fulfillment == fulfillment && entry.Value.Deliveries.Contains(delivery))
                    .Select(entry => entry.Key)
                    .ToList();

                CustomerOrderStatus[] expected =
                    reachable.TryGetValue((fulfillment, delivery), out var status) ? [status] : [];
                Assert.Equal(expected, foundIn);
            }
        }
    }
}
