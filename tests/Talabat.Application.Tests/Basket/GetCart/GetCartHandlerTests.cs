using Talabat.Application.Basket.GetCart;
using Talabat.Application.Tests.TestDoubles;

namespace Talabat.Application.Tests.Basket.GetCart;

public sealed class GetCartHandlerTests
{
    [Fact]
    public async Task Handle_ReturnsEmptyCartWhenNoActiveCartExists()
    {
        var handler = new GetCartHandler(
            new FakeCartRepository(),
            new FakeRestaurantRepository(),
            new FakeClock());

        var result = await handler.Handle(new GetCartQuery(1));

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.Id);
        Assert.Empty(result.Value.Items);
        Assert.Equal(0m, result.Value.CalculatedCurrentTotal.Amount);
    }

    [Fact]
    public async Task Handle_ReturnsEmptyCartWhenActiveCartExpired()
    {
        var restaurant = TestData.CreateRestaurant();
        var expiredCart = TestData.CreateCart(
            restaurant: restaurant,
            createdAt: TestData.UtcNow.AddHours(-2));
        var carts = new FakeCartRepository();
        carts.Carts.Add(expiredCart);
        var restaurants = new FakeRestaurantRepository();
        restaurants.Restaurants.Add(restaurant);

        var handler = new GetCartHandler(carts, restaurants, new FakeClock());

        var result = await handler.Handle(new GetCartQuery(1));

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value.Id);
        Assert.Empty(result.Value.Items);
        Assert.Equal(0m, result.Value.CalculatedCurrentTotal.Amount);
    }

    [Fact]
    public async Task Handle_CalculatesTotalFromCurrentCatalogPrices()
    {
        var restaurant = TestData.CreateRestaurant();
        restaurant.UpdateProductPrice(11, new(75m));
        var cart = TestData.CreateCart(restaurant: restaurant, quantity: 2);

        var carts = new FakeCartRepository();
        carts.Carts.Add(cart);
        var restaurants = new FakeRestaurantRepository();
        restaurants.Restaurants.Add(restaurant);

        var handler = new GetCartHandler(carts, restaurants, new FakeClock());

        var result = await handler.Handle(new GetCartQuery(1));

        Assert.True(result.IsSuccess);
        Assert.Equal(150m, result.Value.CalculatedCurrentTotal.Amount);
        Assert.Equal(75m, Assert.Single(result.Value.Items).CurrentUnitPrice.Amount);
    }

    // Issue #76: a cart line may outlive its product. The cart must stay readable, so the customer can see the line that
    // checkout reports as unavailable and take it out; the line keeps the product's last price.
    [Fact]
    public async Task Handle_KeepsShowingALineWhoseProductWasRemovedAtItsLastPrice()
    {
        var restaurant = TestData.CreateRestaurant();
        var cart = TestData.CreateCart(restaurant: restaurant, quantity: 2);
        restaurant.RemoveProduct(11);

        var carts = new FakeCartRepository();
        carts.Carts.Add(cart);
        var restaurants = new FakeRestaurantRepository();
        restaurants.Restaurants.Add(restaurant);

        var handler = new GetCartHandler(carts, restaurants, new FakeClock());

        var result = await handler.Handle(new GetCartQuery(1));

        Assert.True(result.IsSuccess);
        var line = Assert.Single(result.Value.Items);
        Assert.Equal(11, line.ProductId);
        Assert.Equal(50m, line.CurrentUnitPrice.Amount);
        Assert.Equal(100m, result.Value.CalculatedCurrentTotal.Amount);
    }
}
