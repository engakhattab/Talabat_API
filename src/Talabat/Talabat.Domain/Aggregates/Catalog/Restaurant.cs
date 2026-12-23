using Talabat.Domain.Common;
using Talabat.Domain.Common.Abstractions;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Aggregates.Catalog;

public sealed class Restaurant : AuditableEntity
{
    private readonly List<Product> _products = new();

    public int Id { get; private set; }

    public string Name { get; private set; }

    public string Description { get; private set; }

    public string? ImageUrl { get; private set; }

    public TimeRange OpeningHours { get; private set; }

    public Address PickupAddress { get; private set; }

    /// <summary>Listed: the platform's decision (Admin only). Customers see only listed restaurants.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Paused: the owner's switch to stop taking new orders. No reason and no expiry.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>The Restaurant Owner (a user id), or null while the restaurant is unowned. At most one per restaurant.</summary>
    public int? OwnerId { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>The catalog: every product that is not Removed, unavailable ones included.</summary>
    public IReadOnlyCollection<Product> Products => _products.Where(product => !product.IsRemoved).ToList().AsReadOnly();

    private Restaurant()
    {
        Name = string.Empty;
        Description = string.Empty;
        OpeningHours = new TimeRange(TimeOnly.MinValue, TimeOnly.MaxValue);
        PickupAddress = new Address("Materialization", "Materialization", "0");
    }

    public Restaurant(
        string name,
        string description,
        string? imageUrl,
        TimeRange openingHours,
        Address pickupAddress,
        bool isActive = true)
    {
        Name = Guard.RequiredText(name, nameof(name));
        Description = Guard.RequiredText(description, nameof(description));
        ImageUrl = Guard.OptionalText(imageUrl);
        OpeningHours = openingHours ?? throw new ArgumentNullException(nameof(openingHours));
        PickupAddress = pickupAddress ?? throw new ArgumentNullException(nameof(pickupAddress));
        IsActive = isActive;
    }

    public void UpdatePickupDetails(string name, Address pickupAddress)
    {
        Name = Guard.RequiredText(name, nameof(name));
        PickupAddress = pickupAddress ?? throw new ArgumentNullException(nameof(pickupAddress));
    }

    /// <summary>The owner's part of the profile; the name and pickup address stay with the Admin (spec 013 Q6).</summary>
    public void UpdateDescription(string description)
    {
        Description = Guard.RequiredText(description, nameof(description));
    }

    /// <summary>Makes <paramref name="ownerId"/> the restaurant's single owner. The same owner again is a no-op.</summary>
    public void AssignOwner(int ownerId)
    {
        Guard.Positive(ownerId, nameof(ownerId));

        if (OwnerId == ownerId)
        {
            return;
        }

        OwnerId = ownerId;
    }

    /// <summary>Stops new orders (spec 013 Q5). Already paused is a no-op. Existing order fulfillments are untouched.</summary>
    public void Pause()
    {
        IsPaused = true;
    }

    /// <summary>Takes new orders again. Not paused is a no-op.</summary>
    public void Resume()
    {
        IsPaused = false;
    }

    /// <summary>
    /// Replaces the single daily range, in Cairo time (spec 013 Q15). <paramref name="closesAt"/> before
    /// <paramref name="opensAt"/> crosses midnight; equal times are refused and the current range is kept.
    /// </summary>
    public void UpdateOpeningHours(TimeOnly opensAt, TimeOnly closesAt)
    {
        if (opensAt == closesAt)
        {
            throw new InvalidOpeningHoursException();
        }

        OpeningHours = new TimeRange(opensAt, closesAt);
    }

    /// <summary>Open: Listed, within the Opening Hours and not Paused (CONTEXT.md "Open").</summary>
    public bool IsOpenAt(TimeOnly time)
    {
        return IsActive && !IsPaused && OpeningHours.Contains(time);
    }

    public void Activate()
    {
        IsActive = true;
    }

    public void Deactivate()
    {
        IsActive = false;
    }

    public Product AddProduct(
        string name,
        string description,
        Money currentPrice,
        string? imageUrl,
        bool isAvailable = true)
    {
        var normalizedName = Guard.RequiredText(name, nameof(name));

        EnsureNameIsFree(normalizedName);

        var product = new Product(
            Id,
            normalizedName,
            description,
            currentPrice,
            imageUrl,
            isAvailable);

        _products.Add(product);

        return product;
    }

    public Product? FindProduct(int productId)
    {
        Guard.Positive(productId, nameof(productId));

        return _products.SingleOrDefault(product => product.Id == productId && !product.IsRemoved);
    }

    /// <summary>
    /// The current price of a product, or the last one it had before it was Removed; null when this restaurant never had
    /// the product. Only for showing a cart line that outlived its product: ordering goes through
    /// <see cref="FindProduct"/>, which never finds a removed one.
    /// </summary>
    public Money? FindLastPrice(int productId)
    {
        return _products.SingleOrDefault(product => product.Id == productId)?.CurrentPrice;
    }

    /// <summary>Edits name, description and price together. The new name must be free (spec 013 Q14); a refused edit changes nothing.</summary>
    public void UpdateProduct(int productId, string name, string description, Money currentPrice)
    {
        var product = GetRequiredProduct(productId);

        EnsureNameIsFree(Guard.RequiredText(name, nameof(name)), except: product);
        product.Edit(name, description, currentPrice);
    }

    /// <summary>Takes a product off the catalog for good (Removed). There is no way back; its name is free again.</summary>
    public void RemoveProduct(int productId)
    {
        var product = GetRequiredProduct(productId);

        product.Remove();
    }

    public void UpdateProductPrice(int productId, Money currentPrice)
    {
        var product = GetRequiredProduct(productId);

        product.ChangeCurrentPrice(currentPrice);
    }

    public void MarkProductAvailable(int productId)
    {
        var product = GetRequiredProduct(productId);

        product.MarkAvailable();
    }

    public void MarkProductUnavailable(int productId)
    {
        var product = GetRequiredProduct(productId);

        product.MarkUnavailable();
    }

    private Product GetRequiredProduct(int productId)
    {
        // No product has an id below 1 (an unsaved one has 0), so such an id is simply not found.
        return (productId > 0 ? FindProduct(productId) : null)
            ?? throw new ProductNotFoundException();
    }

    /// <summary>Names are unique, ignoring case, among the products that are not Removed.</summary>
    private void EnsureNameIsFree(string name, Product? except = null)
    {
        if (Products.Any(product =>
                product != except && string.Equals(product.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicateProductException();
        }
    }
}
