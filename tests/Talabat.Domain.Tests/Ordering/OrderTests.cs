using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.Ordering;

// Phase 3 design D7 / §4 B1 test 8: an order snapshots the restaurant name at checkout.
public sealed class OrderTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Order_requires_a_restaurant_name(string? restaurantName)
    {
        Assert.Throws<ArgumentException>(() => CreateOrder(restaurantName!));
    }

    [Fact]
    public void Order_restaurant_name_is_trimmed()
    {
        var order = CreateOrder("  Cairo Grill  ");

        Assert.Equal("Cairo Grill", order.RestaurantName);
    }

    // Design §3: max length equal to Restaurants.Name's (200).
    [Fact]
    public void Order_restaurant_name_longer_than_200_characters_is_rejected()
    {
        Assert.Equal(200, CreateOrder(new string('a', 200)).RestaurantName.Length);
        Assert.Throws<ArgumentException>(() => CreateOrder(new string('a', 201)));
    }

    private static Order CreateOrder(string restaurantName) =>
        Order.CreateFromCheckout(
            customerId: 7,
            restaurantId: 1,
            restaurantName: restaurantName,
            [new CheckoutItemSnapshot(101, "Mixed Grill Plate", new Money(185m), 1)],
            new DeliveryAddressSnapshot("Tahrir Street", "Cairo", "10", "2"),
            Now);
}
