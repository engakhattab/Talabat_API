using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Basket;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence.Configurations;
using Talabat.Infrastructure.Time;

namespace Talabat.Infrastructure.Persistence;

public sealed class TalabatDbContext : IdentityDbContext<User, IdentityRole<int>, int>
{
    private readonly IClock _clock;

    /// <param name="options">The context's options.</param>
    /// <param name="clock">The host's clock. Design-time tools build the context without a host, so without one.</param>
    public TalabatDbContext(DbContextOptions<TalabatDbContext> options, IClock? clock = null)
        : base(options)
    {
        _clock = clock ?? new SystemClock();
    }

    public DbSet<Restaurant> Restaurants => Set<Restaurant>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Cart> Carts => Set<Cart>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    public DbSet<OrderFulfillment> OrderFulfillments => Set<OrderFulfillment>();

    public DbSet<AvailabilityPeriod> AvailabilityPeriods => Set<AvailabilityPeriod>();

    public DbSet<RecordEntry> RecordEntries => Set<RecordEntry>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        TouchRestaurantsOfChangedProducts();

        var agents = AgentsWithAWrittenState();
        if (agents.Count == 0)
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        using var transaction = Database.CurrentTransaction is null ? Database.BeginTransaction() : null;
        var written = base.SaveChanges(acceptAllChangesOnSuccess: false);
        foreach (var agent in agents)
        {
            Database.ExecuteSql(PeriodChangeOf(agent));
        }

        transaction?.Commit();
        if (acceptAllChangesOnSuccess)
        {
            ChangeTracker.AcceptAllChanges();
        }

        return written;
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        TouchRestaurantsOfChangedProducts();

        var agents = AgentsWithAWrittenState();
        if (agents.Count == 0)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        await using var transaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;
        var written = await base.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
        foreach (var agent in agents)
        {
            await Database.ExecuteSqlAsync(PeriodChangeOf(agent), cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        if (acceptAllChangesOnSuccess)
        {
            ChangeTracker.AcceptAllChanges();
        }

        return written;
    }

    /// <summary>
    /// The delivery agents whose state this save writes. Each one's availability period is written with it, in the same
    /// transaction (ADR-0004); here rather than in the use cases, because many of them change a state and one that
    /// forgot would leave a gap that can't be recovered. The state may turn out to be unchanged (an update that writes
    /// every column): <see cref="AvailabilityLog.ChangeState"/> then does nothing.
    /// </summary>
    private List<EntityEntry<User>> AgentsWithAWrittenState() =>
        ChangeTracker.Entries<User>()
            .Where(user => user.Entity.DeliveryAgentStatus is not null)
            .Where(user => user.State == EntityState.Added
                || (user.State == EntityState.Modified
                    && user.Property(entity => entity.DeliveryAgentStatus).IsModified))
            .ToList();

    // The id is read from the entry: until the save is accepted, a new user's own Id is not set yet.
    private FormattableString PeriodChangeOf(EntityEntry<User> agent) =>
        AvailabilityLog.ChangeState(
            agent.Property(user => user.Id).CurrentValue,
            agent.Entity.DeliveryAgentStatus!.Value,
            _clock.UtcNow);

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
