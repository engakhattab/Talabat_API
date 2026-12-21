using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.Catalog;

/// <summary>Restaurant ownership (spec 013, Domain; issue #71): at most one owner per restaurant.</summary>
public sealed class RestaurantOwnershipTests
{
    private const int OwnerId = 42;

    [Fact]
    public void New_restaurant_has_no_owner()
    {
        var restaurant = CreateRestaurant();

        Assert.Null(restaurant.OwnerId);
    }

    [Fact]
    public void AssignOwner_sets_the_owner()
    {
        var restaurant = CreateRestaurant();

        restaurant.AssignOwner(OwnerId);

        Assert.Equal(OwnerId, restaurant.OwnerId);
    }

    [Fact]
    public void AssignOwner_with_the_same_owner_is_a_no_op()
    {
        var restaurant = CreateRestaurant();
        restaurant.AssignOwner(OwnerId);

        restaurant.AssignOwner(OwnerId);

        Assert.Equal(OwnerId, restaurant.OwnerId);
    }

    [Fact]
    public void AssignOwner_with_another_owner_replaces_the_single_owner()
    {
        var restaurant = CreateRestaurant();
        restaurant.AssignOwner(OwnerId);

        restaurant.AssignOwner(OwnerId + 1);

        Assert.Equal(OwnerId + 1, restaurant.OwnerId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void AssignOwner_refuses_an_invalid_owner_id_and_keeps_the_current_owner(int invalidOwnerId)
    {
        var restaurant = CreateRestaurant();
        restaurant.AssignOwner(OwnerId);

        Assert.Throws<ArgumentOutOfRangeException>(() => restaurant.AssignOwner(invalidOwnerId));
        Assert.Equal(OwnerId, restaurant.OwnerId);
    }

    private static Restaurant CreateRestaurant()
    {
        return new Restaurant(
            "Cairo Grill",
            "Charcoal grilled meals and sides.",
            imageUrl: null,
            new TimeRange(new TimeOnly(10, 0), new TimeOnly(23, 0)),
            new Address("Tahrir Street", "Cairo", "12"));
    }
}
