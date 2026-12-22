using Talabat.Application.Basket.Models;
using Talabat.Domain.Aggregates.Basket;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Basket.Mapping;

public static class CartMapper
{
    private static readonly TimeSpan CartExpirationPeriod = TimeSpan.FromHours(1);

    public static CartDetails ToDetails(Cart cart, Restaurant restaurant)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(restaurant);

        // A line may outlive its product: a Removed product keeps its last price here, so the customer can still open the
        // cart and take the line out. Checkout is what refuses it (unavailableItems).
        var currentPrices = cart.Items
            .Select(item => (item.ProductId, Price: restaurant.FindLastPrice(item.ProductId)))
            .Where(line => line.Price is not null)
            .ToDictionary(line => line.ProductId, line => line.Price!);

        var total = cart.GetTotal(currentPrices);

        var lineItems = cart.Items
            .Select(item =>
            {
                if (!currentPrices.TryGetValue(item.ProductId, out var currentPrice))
                {
                    throw new CurrentProductPriceMissingException(item.ProductId);
                }

                return new CartLineItem(
                    item.ProductId,
                    item.ProductName,
                    item.Quantity,
                    currentPrice,
                    currentPrice.Multiply(item.Quantity));
            })
            .ToList()
            .AsReadOnly();

        return new CartDetails(
            cart.Id,
            cart.CustomerId,
            cart.RestaurantId,
            restaurant.Name,
            cart.Status.ToString(),
            lineItems,
            total,
            cart.CreatedAt.Add(CartExpirationPeriod));
    }
}
