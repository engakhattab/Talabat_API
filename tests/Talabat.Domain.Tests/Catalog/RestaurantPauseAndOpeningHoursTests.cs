using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.Catalog;

/// <summary>
/// Paused, Opening Hours and Open (spec 013 "Domain", Q5, Q13, Q15; issue #75). Open = Listed ∧ within the Opening
/// Hours ∧ not Paused. Pause and Resume are idempotent and carry no reason; the opening range may cross midnight but
/// its start may not equal its end.
/// </summary>
public sealed class RestaurantPauseAndOpeningHoursTests
{
    private static readonly TimeOnly Noon = new(12, 0);

    [Fact]
    public void New_restaurant_is_not_paused()
    {
        var restaurant = CreateRestaurant();

        Assert.False(restaurant.IsPaused);
    }

    [Fact]
    public void Pause_pauses_the_restaurant()
    {
        var restaurant = CreateRestaurant();

        restaurant.Pause();

        Assert.True(restaurant.IsPaused);
    }

    [Fact]
    public void Pausing_a_paused_restaurant_is_a_no_op()
    {
        var restaurant = CreateRestaurant();
        restaurant.Pause();

        restaurant.Pause();

        Assert.True(restaurant.IsPaused);
    }

    [Fact]
    public void Resume_unpauses_the_restaurant()
    {
        var restaurant = CreateRestaurant();
        restaurant.Pause();

        restaurant.Resume();

        Assert.False(restaurant.IsPaused);
    }

    [Fact]
    public void Resuming_a_restaurant_that_is_not_paused_is_a_no_op()
    {
        var restaurant = CreateRestaurant();

        restaurant.Resume();

        Assert.False(restaurant.IsPaused);
    }

    [Fact]
    public void Pause_and_resume_never_change_the_listing()
    {
        var listed = CreateRestaurant();
        var unlisted = CreateRestaurant(isActive: false);

        listed.Pause();
        unlisted.Pause();
        unlisted.Resume();

        Assert.True(listed.IsActive);
        Assert.False(unlisted.IsActive);
    }

    [Fact]
    public void Listed_restaurant_within_its_hours_and_not_paused_is_open()
    {
        var restaurant = CreateRestaurant();

        Assert.True(restaurant.IsOpenAt(Noon));
    }

    [Fact]
    public void Paused_restaurant_is_not_open_within_its_hours()
    {
        var restaurant = CreateRestaurant();

        restaurant.Pause();

        Assert.False(restaurant.IsOpenAt(Noon));
    }

    [Fact]
    public void Resumed_restaurant_is_open_again_within_its_hours()
    {
        var restaurant = CreateRestaurant();
        restaurant.Pause();

        restaurant.Resume();

        Assert.True(restaurant.IsOpenAt(Noon));
    }

    [Fact]
    public void Unlisted_restaurant_is_not_open_within_its_hours()
    {
        var restaurant = CreateRestaurant(isActive: false);

        Assert.False(restaurant.IsOpenAt(Noon));
    }

    [Fact]
    public void Listed_restaurant_outside_its_hours_is_not_open()
    {
        var restaurant = CreateRestaurant();

        Assert.False(restaurant.IsOpenAt(new TimeOnly(23, 30)));
    }

    [Fact]
    public void UpdateOpeningHours_replaces_the_daily_range()
    {
        var restaurant = CreateRestaurant();

        restaurant.UpdateOpeningHours(new TimeOnly(8, 0), new TimeOnly(11, 0));

        Assert.Equal(new TimeRange(new TimeOnly(8, 0), new TimeOnly(11, 0)), restaurant.OpeningHours);
        Assert.False(restaurant.IsOpenAt(Noon));
        Assert.True(restaurant.IsOpenAt(new TimeOnly(9, 0)));
    }

    [Fact]
    public void UpdateOpeningHours_may_cross_midnight()
    {
        var restaurant = CreateRestaurant();

        restaurant.UpdateOpeningHours(new TimeOnly(18, 0), new TimeOnly(2, 0));

        Assert.True(restaurant.IsOpenAt(new TimeOnly(23, 0)));
        Assert.True(restaurant.IsOpenAt(new TimeOnly(1, 30)));
        Assert.False(restaurant.IsOpenAt(new TimeOnly(2, 0)));
        Assert.False(restaurant.IsOpenAt(Noon));
    }

    [Fact]
    public void UpdateOpeningHours_refuses_a_start_equal_to_the_end_and_keeps_the_current_hours()
    {
        var restaurant = CreateRestaurant();
        var before = restaurant.OpeningHours;

        Assert.Throws<InvalidOpeningHoursException>(
            () => restaurant.UpdateOpeningHours(new TimeOnly(9, 0), new TimeOnly(9, 0)));
        Assert.Equal(before, restaurant.OpeningHours);
    }

    [Fact]
    public void UpdateOpeningHours_never_changes_the_pause()
    {
        var restaurant = CreateRestaurant();
        restaurant.Pause();

        restaurant.UpdateOpeningHours(new TimeOnly(0, 0), new TimeOnly(23, 59));

        Assert.True(restaurant.IsPaused);
        Assert.False(restaurant.IsOpenAt(Noon));
    }

    private static Restaurant CreateRestaurant(bool isActive = true)
    {
        return new Restaurant(
            "Cairo Grill",
            "Charcoal grilled meals and sides.",
            imageUrl: null,
            new TimeRange(new TimeOnly(10, 0), new TimeOnly(23, 0)),
            new Address("Tahrir Street", "Cairo", "12"),
            isActive);
    }
}
