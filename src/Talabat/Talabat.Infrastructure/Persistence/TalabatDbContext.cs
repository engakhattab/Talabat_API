using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Talabat.Domain.Aggregates.Basket;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence.Configurations;

namespace Talabat.Infrastructure.Persistence;

public sealed class TalabatDbContext : IdentityDbContext<User, IdentityRole<int>, int>
{
    public TalabatDbContext(DbContextOptions<TalabatDbContext> options)
        : base(options)
    {
    }

    public DbSet<Restaurant> Restaurants => Set<Restaurant>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Cart> Carts => Set<Cart>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    public DbSet<OrderFulfillment> OrderFulfillments => Set<OrderFulfillment>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        TouchRestaurantsOfChangedProducts();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        TouchRestaurantsOfChangedProducts();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// The restaurant's RowVersion guards its whole aggregate (spec 013 Q10), but SQL Server changes it only when the
    /// restaurant's own row is written. So a change to one of its products also writes the restaurant row; two
    /// simultaneous saves on one restaurant then collide even when they touch different products. Here rather than in an
    /// interceptor because no host can forget to register it.
    /// </summary>
    private void TouchRestaurantsOfChangedProducts()
    {
        var restaurantIds = ChangeTracker.Entries<Product>()
            .Where(IsChanged)
            .Select(entry => entry.Entity.RestaurantId)
            .ToHashSet();
        if (restaurantIds.Count == 0)
        {
            return;
        }

        foreach (var restaurant in ChangeTracker.Entries<Restaurant>()
                     .Where(entry => entry.State == EntityState.Unchanged && restaurantIds.Contains(entry.Entity.Id))
                     .ToList())
        {
            restaurant.Property(entity => entity.ModifiedAt).IsModified = true;
        }
    }

    // A new price replaces the owned Money, which has an entry of its own: the product's entry stays Unchanged.
    private static bool IsChanged(EntityEntry<Product> product) =>
        product.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
        || product.Reference(entity => entity.CurrentPrice).TargetEntry?.State
            is EntityState.Added or EntityState.Modified;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TalabatDbContext).Assembly);
    }
}
