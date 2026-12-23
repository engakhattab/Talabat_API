using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.Ordering;

// Phase 6b B2 (spec 008 test 9): an order's dishes are counted by quantity, so 2 plates + 1 sandwich = 3.
public sealed class OrderDishCountTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Dishes_are_counted_by_quantity_across_lines()
    {
        var order = Order.CreateFromCheckout(
            customerId: 1,
            restaurantId: 1,
            restaurantName: "Cairo Grill",
            [
                new CheckoutItemSnapshot(101, "Kofta plate", new Money(80m), 2),
                new CheckoutItemSnapshot(102, "Liver sandwich", new Money(35m), 1)
            ],
            new DeliveryAddressSnapshot("Street", "Cairo", "1"),
            Now);

        Assert.Equal(3, order.CountDishes());
    }

    [Fact]
    public void A_single_line_counts_its_quantity()
    {
        var order = Order.CreateFromCheckout(
            customerId: 1,
            restaurantId: 1,
            restaurantName: "Cairo Grill",
            [new CheckoutItemSnapshot(101, "Kofta plate", new Money(80m), 4)],
            new DeliveryAddressSnapshot("Street", "Cairo", "1"),
            Now);

        Assert.Equal(4, order.CountDishes());
    }
}
