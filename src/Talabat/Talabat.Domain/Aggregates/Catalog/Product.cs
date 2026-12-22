using Talabat.Domain.Common;
using Talabat.Domain.Common.Abstractions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Aggregates.Catalog;

public sealed class Product : AuditableEntity
{
    public int Id { get; private set; }

    public int RestaurantId { get; private set; }

    public string Name { get; private set; }

    public string Description { get; private set; }

    public Money CurrentPrice { get; private set; }

    public bool IsAvailable { get; private set; }

    public string? ImageUrl { get; private set; }

    /// <summary>
    /// Removed: taken off the catalog for good (CONTEXT.md). The row stays because past orders and open carts refer to
    /// it; <see cref="Restaurant"/> keeps it out of every lookup. Not the audit soft delete, which can be restored.
    /// </summary>
    public bool IsRemoved { get; private set; }

    private Product()
    {
        Name = string.Empty;
        Description = string.Empty;
        CurrentPrice = Money.Zero;
    }

    internal Product(
        int restaurantId,
        string name,
        string description,
        Money currentPrice,
        string? imageUrl,
        bool isAvailable = true)
    {
        RestaurantId = Guard.Positive(restaurantId, nameof(restaurantId));
        Name = Guard.RequiredText(name, nameof(name));
        Description = Guard.RequiredText(description, nameof(description));
        CurrentPrice = currentPrice ?? throw new ArgumentNullException(nameof(currentPrice));
        ImageUrl = Guard.OptionalText(imageUrl);
        IsAvailable = isAvailable;
    }

    internal void Edit(string name, string description, Money currentPrice)
    {
        // Every value is checked before the first one is assigned, so a refused edit changes nothing.
        var newName = Guard.RequiredText(name, nameof(name));
        var newDescription = Guard.RequiredText(description, nameof(description));
        ArgumentNullException.ThrowIfNull(currentPrice);

        Name = newName;
        Description = newDescription;
        CurrentPrice = currentPrice;
    }

    internal void Remove()
    {
        IsRemoved = true;
    }

    internal void ChangeCurrentPrice(Money currentPrice)
    {
        CurrentPrice = currentPrice ?? throw new ArgumentNullException(nameof(currentPrice));
    }

    internal void MarkAvailable()
    {
        IsAvailable = true;
    }

    internal void MarkUnavailable()
    {
        IsAvailable = false;
    }
}
