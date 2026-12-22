using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Tests.Catalog;

/// <summary>
/// Catalog editing (spec 013 "Profile" and "Products", Q6, Q14; issue #76): the owner edits the description and the
/// products. A Removed product is gone for good: no lookup finds it, its name is free again, and every action on it is
/// product-not-found.
/// </summary>
public sealed class RestaurantCatalogEditingTests
{
    private const int KoshariId = 11;
    private const int TagineId = 12;

    // ---- Description -------------------------------------------------------------------------------------------

    [Fact]
    public void UpdateDescription_replaces_the_description_trimmed_and_nothing_else()
    {
        var restaurant = CreateRestaurant();
        var address = restaurant.PickupAddress;

        restaurant.UpdateDescription("  Now with a garden.  ");

        Assert.Equal("Now with a garden.", restaurant.Description);
        Assert.Equal("Cairo Grill", restaurant.Name);
        Assert.Equal(address, restaurant.PickupAddress);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void UpdateDescription_refuses_an_empty_text_and_keeps_the_description(string description)
    {
        var restaurant = CreateRestaurant();

        Assert.Throws<ArgumentException>(() => restaurant.UpdateDescription(description));
        Assert.Equal("Charcoal grilled meals and sides.", restaurant.Description);
    }

    // ---- Edit --------------------------------------------------------------------------------------------------

    [Fact]
    public void UpdateProduct_changes_name_description_and_price_and_keeps_the_rest()
    {
        var restaurant = CreateRestaurant();
        restaurant.MarkProductUnavailable(KoshariId);

        restaurant.UpdateProduct(KoshariId, "  Large Koshari ", " Bigger bowl. ", new Money(65m));

        var product = restaurant.FindProduct(KoshariId)!;
        Assert.Equal("Large Koshari", product.Name);
        Assert.Equal("Bigger bowl.", product.Description);
        Assert.Equal(65m, product.CurrentPrice.Amount);
        Assert.False(product.IsAvailable);
        Assert.Equal("/images/koshari.webp", product.ImageUrl);
    }

    [Fact]
    public void UpdateProduct_may_keep_or_recase_its_own_name()
    {
        var restaurant = CreateRestaurant();

        restaurant.UpdateProduct(KoshariId, "KOSHARI", "Rice and lentils.", new Money(50m));

        Assert.Equal("KOSHARI", restaurant.FindProduct(KoshariId)!.Name);
    }

    [Fact]
    public void Renaming_to_another_products_name_is_refused_whatever_the_case_and_changes_nothing()
    {
        var restaurant = CreateRestaurant();

        Assert.Throws<DuplicateProductException>(
            () => restaurant.UpdateProduct(KoshariId, " tagine ", "Changed.", new Money(1m)));

        AssertKoshariUntouched(restaurant);
    }

    [Fact]
    public void UpdateProduct_with_an_empty_description_changes_nothing()
    {
        var restaurant = CreateRestaurant();

        Assert.Throws<ArgumentException>(
            () => restaurant.UpdateProduct(KoshariId, "New name", " ", new Money(1m)));

        AssertKoshariUntouched(restaurant);
    }

    [Fact]
    public void Adding_a_product_whose_name_is_taken_is_refused_whatever_the_case()
    {
        var restaurant = CreateRestaurant();

        Assert.Throws<DuplicateProductException>(
            () => restaurant.AddProduct("kOSHARI", "Another one.", new Money(10m), null));
        Assert.Equal(2, restaurant.Products.Count);
    }

    // ---- Remove ------------------------------------------------------------------------------------------------

    [Fact]
    public void Removed_product_is_excluded_from_the_catalog_and_from_lookups()
    {
        var restaurant = CreateRestaurant();

        restaurant.RemoveProduct(KoshariId);

        Assert.Equal(TagineId, Assert.Single(restaurant.Products).Id);
        Assert.Null(restaurant.FindProduct(KoshariId));
        Assert.NotNull(restaurant.FindProduct(TagineId));
    }

    [Fact]
    public void Name_of_a_removed_product_can_be_reused_by_a_new_product()
    {
        var restaurant = CreateRestaurant();
        restaurant.RemoveProduct(KoshariId);

        var product = restaurant.AddProduct("Koshari", "The new recipe.", new Money(55m), null);

        Assert.Contains(product, restaurant.Products);
        Assert.Null(restaurant.FindProduct(KoshariId));
    }

    [Fact]
    public void Name_of_a_removed_product_can_be_taken_by_a_rename()
    {
        var restaurant = CreateRestaurant();
        restaurant.RemoveProduct(KoshariId);

        restaurant.UpdateProduct(TagineId, "Koshari", "Renamed.", new Money(80m));

        Assert.Equal("Koshari", restaurant.FindProduct(TagineId)!.Name);
    }

    public static TheoryData<string> ProductActions => new("edit", "price", "available", "unavailable", "remove");

    [Theory]
    [MemberData(nameof(ProductActions))]
    public void Any_action_on_a_removed_product_is_product_not_found(string action)
    {
        var restaurant = CreateRestaurant();
        restaurant.RemoveProduct(KoshariId);

        Assert.Throws<ProductNotFoundException>(() => Act(restaurant, action, KoshariId));
        Assert.Null(restaurant.FindProduct(KoshariId));
    }

    [Theory]
    [MemberData(nameof(ProductActions))]
    public void Any_action_on_an_unknown_product_is_product_not_found(string action)
    {
        var restaurant = CreateRestaurant();

        Assert.Throws<ProductNotFoundException>(() => Act(restaurant, action, 999));
        Assert.Throws<ProductNotFoundException>(() => Act(restaurant, action, 0));
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static void Act(Restaurant restaurant, string action, int productId)
    {
        switch (action)
        {
            case "edit": restaurant.UpdateProduct(productId, "Other", "Other.", new Money(5m)); break;
            case "price": restaurant.UpdateProductPrice(productId, new Money(5m)); break;
            case "available": restaurant.MarkProductAvailable(productId); break;
            case "unavailable": restaurant.MarkProductUnavailable(productId); break;
            case "remove": restaurant.RemoveProduct(productId); break;
            default: throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }

    private static void AssertKoshariUntouched(Restaurant restaurant)
    {
        var product = restaurant.FindProduct(KoshariId)!;
        Assert.Equal("Koshari", product.Name);
        Assert.Equal("Rice and lentils.", product.Description);
        Assert.Equal(50m, product.CurrentPrice.Amount);
    }

    private static Restaurant CreateRestaurant()
    {
        var restaurant = new Restaurant(
            "Cairo Grill",
            "Charcoal grilled meals and sides.",
            imageUrl: null,
            new TimeRange(new TimeOnly(10, 0), new TimeOnly(23, 0)),
            new Address("Tahrir Street", "Cairo", "12"));
        SetId(restaurant, 1);
        SetId(restaurant.AddProduct("Koshari", "Rice and lentils.", new Money(50m), "/images/koshari.webp"), KoshariId);
        SetId(restaurant.AddProduct("Tagine", "Slow cooked.", new Money(80m), null), TagineId);
        return restaurant;
    }

    private static void SetId(object entity, int id) => entity.GetType().GetProperty("Id")!.SetValue(entity, id);
}
