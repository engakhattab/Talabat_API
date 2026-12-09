using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Talabat.Application.Basket.AddItem;
using Talabat.Application.Basket.ClearCart;
using Talabat.Application.Common.Results;
using Talabat.Application.Ordering.Checkout;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Infrastructure.Development.E2E;

/// <summary>
/// <c>prepare-delivery</c> (design 012, issue #50). Gives the Delivery E2E suite two named, unassigned orders owned by a
/// dedicated marker-owned fixture Customer: <c>notReady</c> (fulfillment Accepted) and <c>readyForPickup</c>
/// (fulfillment ReadyForPickup). Orders are created only through the real use cases: cart → checkout → the order
/// advancer acting as the Admin on the restaurant's behalf, so every business rule applies (BR-DEL-016 creates the
/// Delivery at acceptance). Pristine fixtures are returned as they are; anything else is refused as dirty until
/// <c>restore-delivery</c> (T3) can heal it.
/// </summary>
public sealed class E2EDeliveryFixtures : IE2EDeliveryFixtures
{
    private const string Operation = "prepare-delivery";

    private readonly IServiceProvider _services;
    private readonly TalabatDbContext _dbContext;
    private readonly UserManager<User> _userManager;
    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly E2EProvisioningOptions _options;

    public E2EDeliveryFixtures(
        IServiceProvider services,
        TalabatDbContext dbContext,
        UserManager<User> userManager,
        IHostEnvironment environment,
        IConfiguration configuration,
        IOptions<E2EProvisioningOptions> options)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    private string Marker => _options.Marker.Trim();

    private string CustomerEmail => _options.DeliveryFixtureCustomerEmail.Trim();

    private string CustomerDisplayName => $"Talabat E2E Delivery Fixture Customer [{Marker}]";

    private string AddressLabel => $"E2E Delivery Fixture Address [{Marker}]";

    public async Task<E2EDeliveryFixturesResult> PrepareAsync(CancellationToken cancellationToken = default)
    {
        // Every refusal that needs no data happens before the database is touched.
        E2EEnvironmentGuard.EnsureAllowed(_environment, _options);
        ValidateConfiguration();

        var prerequisites = await LoadPrerequisitesAsync(cancellationToken);
        var customer = await EnsureFixtureCustomerAsync(cancellationToken);

        var active = await LoadActiveOrdersAsync(customer.Id, cancellationToken);
        if (active.Count == 0 && prerequisites.Agent.DeliveryAgentStatus == DeliveryAgentStatus.Available)
        {
            var notReady = await CreateOrderAsync(customer, prerequisites, E2EAdvanceTarget.Accepted, cancellationToken);
            var ready = await CreateOrderAsync(customer, prerequisites, E2EAdvanceTarget.ReadyForPickup, cancellationToken);
            return Result(prerequisites, notReady, ready);
        }

        var pristine = FindPristine(active, prerequisites.Agent);
        if (pristine is null)
        {
            throw new E2EProvisioningException(
                "delivery_fixtures_dirty",
                "The Delivery fixtures were changed (claimed, progressed, extra or missing order, or the test agent is not " +
                "Available). Restore them before preparing again.");
        }

        return Result(prerequisites, pristine.Value.NotReady, pristine.Value.Ready);
    }

    public Task<E2EDeliveryRestoreResult> RestoreAsync(CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException();
    }

    private void ValidateConfiguration()
    {
        if (string.IsNullOrWhiteSpace(_options.Marker)
            || Marker.Length < 8
            || string.IsNullOrWhiteSpace(_options.CustomerEmailMarker)
            || string.IsNullOrWhiteSpace(_options.DeliveryFixtureCustomerEmail)
            || !CustomerEmail.Contains(_options.CustomerEmailMarker, StringComparison.OrdinalIgnoreCase)
            || _options.Catalog is null
            || string.IsNullOrWhiteSpace(_options.Catalog.RestaurantName)
            || string.IsNullOrWhiteSpace(_options.Catalog.HappyProductName))
        {
            throw new E2EProvisioningException(
                "invalid_fixture_configuration",
                "E2E fixture markers or the Delivery fixture Customer email are missing or invalid.");
        }
    }

    /// <summary>The fixtures <c>prepare</c> owns. prepare-delivery never creates them itself.</summary>
    private async Task<Prerequisites> LoadPrerequisitesAsync(CancellationToken cancellationToken)
    {
        var restaurantOwnership = $"[{Marker}] fixture:restaurant";
        var productOwnership = $"[{Marker}] fixture:happy-product";

        var restaurant = await _dbContext.Restaurants
            .Include("_products")
            .SingleOrDefaultAsync(
                candidate => candidate.Name == _options.Catalog.RestaurantName
                    && candidate.Description == restaurantOwnership,
                cancellationToken);
        var product = restaurant?.Products.SingleOrDefault(candidate =>
            string.Equals(candidate.Description, productOwnership, StringComparison.OrdinalIgnoreCase)
            && candidate.IsAvailable);

        var staff = await new E2EStaffFixtures(_dbContext, _userManager, _configuration, _options)
            .FindAsync(cancellationToken);

        if (restaurant is null
            || product is null
            || staff.Admin is null
            || staff.Agent is null
            || staff.Agent.AgentApprovalStatus != AgentApprovalStatus.Approved)
        {
            throw new E2EProvisioningException(
                "delivery_prerequisites_missing",
                "The catalog, test Admin or approved test Delivery Agent fixture is missing. Run the prepare operation first.");
        }

        return new Prerequisites(restaurant, product, staff.Agent);
    }

    /// <summary>Creates or repairs the fixture Customer. A user at that email that is not marker-owned is never taken over.</summary>
    private async Task<User> EnsureFixtureCustomerAsync(CancellationToken cancellationToken)
    {
        var normalizedEmail = _userManager.NormalizeEmail(CustomerEmail);
        var matches = await _dbContext.Users
            .IgnoreQueryFilters()
            .Include("_addresses")
            .Where(user => user.NormalizedEmail == normalizedEmail)
            .ToListAsync(cancellationToken);

        if (matches.Count > 1)
        {
            throw new E2EProvisioningException(
                "ambiguous_delivery_customer_fixture",
                "More than one user matches the Delivery fixture Customer email.");
        }

        User customer;
        if (matches.Count == 0)
        {
            await IdentityDataSeeder.SeedRolesAsync(_services);
            customer = User.Register(CustomerEmail, CustomerEmail, CustomerDisplayName);
            customer.InitializeCustomerProfile(CustomerDisplayName, 30, null);
            EnsureSucceeded(await _userManager.CreateAsync(customer), "delivery_customer_create_failed");
        }
        else
        {
            customer = matches[0];
            if (!string.Equals(customer.FullName, CustomerDisplayName, StringComparison.Ordinal))
            {
                throw new E2EProvisioningException(
                    "delivery_customer_fixture_not_owned",
                    "The user at the Delivery fixture Customer email is not an owned synthetic fixture.");
            }

            customer.Restore(DateTime.UtcNow, Marker);
            customer.Activate();
            if (!customer.UserType.HasFlag(UserType.Customer))
            {
                customer.InitializeCustomerProfile(CustomerDisplayName, 30, null);
            }
        }

        if (!await _userManager.IsInRoleAsync(customer, IdentityRoleNames.Customer))
        {
            EnsureSucceeded(
                await _userManager.AddToRoleAsync(customer, IdentityRoleNames.Customer),
                "delivery_customer_role_assignment_failed");
        }

        if (!customer.Addresses.Any(address => address.Details.Street == AddressLabel))
        {
            customer.AddAddress(new Address(AddressLabel, "Cairo", "E2E-D"), makeDefault: true);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return customer;
    }

    /// <summary>The fixture Customer's orders that have not ended, with their fulfillment and Delivery.</summary>
    private async Task<List<ActiveOrder>> LoadActiveOrdersAsync(int customerId, CancellationToken cancellationToken)
    {
        var orders = await (
                from order in _dbContext.Orders.AsNoTracking()
                where order.CustomerId == customerId
                join fulfillment in _dbContext.OrderFulfillments.AsNoTracking() on order.Id equals fulfillment.OrderId
                join delivery in _dbContext.Deliveries.AsNoTracking() on order.Id equals delivery.OrderId into deliveries
                from delivery in deliveries.DefaultIfEmpty()
                select new ActiveOrder(
                    order.Id,
                    fulfillment.Status,
                    delivery == null ? null : delivery.Id,
                    delivery == null ? null : delivery.Status,
                    delivery == null ? null : delivery.AssignedAgentId))
            .ToListAsync(cancellationToken);

        return orders.Where(order => !order.HasEnded).ToList();
    }

    /// <summary>Exactly one Accepted and one ReadyForPickup order, both Deliveries pending and unassigned, agent Available.</summary>
    private static (E2EDeliveryFixtureOrder NotReady, E2EDeliveryFixtureOrder Ready)? FindPristine(
        IReadOnlyList<ActiveOrder> active,
        User agent)
    {
        if (active.Count != 2
            || agent.DeliveryAgentStatus != DeliveryAgentStatus.Available
            || active.Any(order => order.DeliveryStatus != DeliveryStatus.PendingAssignment || order.AssignedAgentId is not null))
        {
            return null;
        }

        var notReady = active.SingleOrDefault(order => order.FulfillmentStatus == OrderFulfillmentStatus.Accepted);
        var ready = active.SingleOrDefault(order => order.FulfillmentStatus == OrderFulfillmentStatus.ReadyForPickup);
        return notReady is null || ready is null
            ? null
            : (notReady.ToFixture(), ready.ToFixture());
    }

    /// <summary>
    /// One order through the real use cases, in its own DI scope (a fresh DbContext): checkout's owned order items
    /// cannot share a change tracker with an order placed earlier, exactly like two separate API requests.
    /// </summary>
    private async Task<E2EDeliveryFixtureOrder> CreateOrderAsync(
        User customer,
        Prerequisites prerequisites,
        E2EAdvanceTarget target,
        CancellationToken cancellationToken)
    {
        await using var scope = _services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        T Handler<T>() where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

        // A leftover cart (e.g. from an interrupted run) is emptied; "no cart" is the normal case.
        await Handler<ClearCartHandler>().Handle(new ClearCartCommand(customer.Id), cancellationToken);

        Ensure("add-to-cart", await Handler<AddCartItemHandler>().Handle(
            new AddCartItemCommand(customer.Id, prerequisites.Restaurant.Id, prerequisites.Product.Id, 1),
            cancellationToken));

        var addressId = customer.Addresses.Single(address => address.Details.Street == AddressLabel).Id;
        var checkout = await Handler<CheckoutHandler>().Handle(new CheckoutCommand(customer.Id, addressId), cancellationToken);
        Ensure("checkout", checkout);
        if (checkout.Value is not CheckoutSucceededOutcome placed)
        {
            throw new E2EProvisioningException("step_refused", "The checkout step did not place an order.");
        }

        await Handler<IE2EOrderAdvancer>().AdvanceAsync(placed.OrderId, target, cancellationToken);

        var deliveryId = await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Deliveries.AsNoTracking()
            .Where(delivery => delivery.OrderId == placed.OrderId)
            .Select(delivery => delivery.Id)
            .SingleAsync(cancellationToken);

        return new E2EDeliveryFixtureOrder(placed.OrderId, deliveryId);
    }

    private E2EDeliveryFixturesResult Result(
        Prerequisites prerequisites,
        E2EDeliveryFixtureOrder notReady,
        E2EDeliveryFixtureOrder ready)
    {
        return new E2EDeliveryFixturesResult(
            SchemaVersion: 1,
            Operation: Operation,
            Healed: false,
            Agent: new E2EStaffResult(prerequisites.Agent.Id, prerequisites.Agent.Email!),
            Restaurant: new E2ERestaurantResult(prerequisites.Restaurant.Id, prerequisites.Restaurant.Name),
            Orders: new E2EDeliveryFixtureOrders(notReady, ready));
    }

    private static void Ensure<T>(string step, UseCaseResult<T> result)
    {
        if (result.IsFailure)
        {
            throw new E2EProvisioningException(
                "step_refused",
                $"The {step} step was refused [{result.Error!.Code}]: {result.Error.Message}");
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string code)
    {
        if (!result.Succeeded)
        {
            throw new E2EProvisioningException(code, "ASP.NET Core Identity rejected the E2E fixture operation.");
        }
    }

    private sealed record Prerequisites(Restaurant Restaurant, Product Product, User Agent);

    private sealed record ActiveOrder(
        int OrderId,
        OrderFulfillmentStatus FulfillmentStatus,
        int? DeliveryId,
        DeliveryStatus? DeliveryStatus,
        int? AssignedAgentId)
    {
        public bool HasEnded =>
            FulfillmentStatus is OrderFulfillmentStatus.Rejected or OrderFulfillmentStatus.Cancelled
            || DeliveryStatus is Domain.Aggregates.DeliveryManagement.DeliveryStatus.Delivered
                or Domain.Aggregates.DeliveryManagement.DeliveryStatus.Cancelled
                or Domain.Aggregates.DeliveryManagement.DeliveryStatus.Failed;

        public E2EDeliveryFixtureOrder ToFixture() => new(OrderId, DeliveryId!.Value);
    }
}
