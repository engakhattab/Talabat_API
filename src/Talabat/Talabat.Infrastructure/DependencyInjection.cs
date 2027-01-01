using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Abstractions;
using Talabat.Application.AdminAgents;
using Talabat.Application.AdminOrders;
using Talabat.Application.AdminOverview;
using Talabat.Application.Fulfillment;
using Talabat.Application.RecordEntries;
using Talabat.Domain.DomainServices.StuckOrders;
using Talabat.Domain.Interfaces;
using Talabat.Infrastructure.Persistence;
using Talabat.Infrastructure.Persistence.Auditing;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence.Repositories;
using Talabat.Infrastructure.Persistence.Queries;
using Talabat.Application.RestaurantOwners.Queries;
using Talabat.Infrastructure.Time;
using Talabat.Infrastructure.Development.E2E;

namespace Talabat.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("TalabatDb")
            ?? throw new InvalidOperationException(
                "Connection string 'TalabatDb' is not configured.");

        services.AddSingleton<AuditableEntitySaveChangesInterceptor>();
        services.AddDbContext<TalabatDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString);
            options.AddInterceptors(
                serviceProvider.GetRequiredService<AuditableEntitySaveChangesInterceptor>());
        });

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ICurrentUserCapabilityResolver, CurrentUserCapabilityResolver>();
        services.AddScoped<IRestaurantRepository, RestaurantRepository>();
        services.AddScoped<ICartRepository, CartRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IDeliveryRepository, DeliveryRepository>();
        services.AddScoped<IOrderFulfillmentRepository, OrderFulfillmentRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IUserCapabilityService, UserCapabilityService>();
        services.AddScoped<IAgentLastSeenRecorder, AgentLastSeenRecorder>();
        services.AddScoped<IRestaurantOwnerQueries, RestaurantOwnerQueries>();
        services.AddScoped<IRecordEntryRepository, RecordEntryRepository>();
        services.AddScoped<IRecordQueries, RecordQueries>();
        services.AddScoped<IAdminOrderQueries, AdminOrderQueries>();
        services.AddScoped<IAdminOverviewQueries, AdminOverviewQueries>();
        services.AddScoped<IAdminAgentQueries, AdminAgentQueries>();

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IRestaurantLocalTimeProvider, RestaurantLocalTimeProvider>();
        services.AddSingleton(BindOrderFulfillmentOptions(configuration));
        services.AddSingleton(BindStuckOrderLimits(configuration));

        services.Configure<E2EProvisioningOptions>(
            configuration.GetSection(E2EProvisioningOptions.SectionName));
        services.AddScoped<IE2EProvisioner, E2EProvisioner>();
        services.AddScoped<IE2EOrderAdvancer, E2EOrderAdvancer>();
        services.AddScoped<IE2EDeliveryFixtures, E2EDeliveryFixtures>();

        return services;
    }

    private static OrderFulfillmentOptions BindOrderFulfillmentOptions(IConfiguration configuration)
    {
        var options = configuration.GetSection(OrderFulfillmentOptions.SectionName).Get<OrderFulfillmentOptions>()
            ?? new OrderFulfillmentOptions();

        if (options.AcceptanceWindow <= TimeSpan.Zero)
        {
            throw new InvalidOperationException(
                $"{OrderFulfillmentOptions.SectionName}:{nameof(OrderFulfillmentOptions.AcceptanceWindow)} "
                + $"must be greater than zero (configured: {options.AcceptanceWindow}).");
        }

        return options;
    }

    // Domain holds the limits and knows nothing of configuration, so the section is named here.
    private const string StuckOrdersSection = "StuckOrders";

    private static StuckOrderLimits BindStuckOrderLimits(IConfiguration configuration)
    {
        var limits = configuration.GetSection(StuckOrdersSection).Get<StuckOrderLimits>()
            ?? new StuckOrderLimits();

        foreach (var (name, limit) in new[]
        {
            (nameof(StuckOrderLimits.KitchenSlow), limits.KitchenSlow),
            (nameof(StuckOrderLimits.NoAgent), limits.NoAgent),
            (nameof(StuckOrderLimits.AgentNotArrived), limits.AgentNotArrived),
            (nameof(StuckOrderLimits.FoodNotPickedUp), limits.FoodNotPickedUp),
            (nameof(StuckOrderLimits.DropOffLate), limits.DropOffLate)
        })
        {
            if (limit <= TimeSpan.Zero)
            {
                throw new InvalidOperationException(
                    $"{StuckOrdersSection}:{name} must be greater than zero (configured: {limit}).");
            }
        }

        return limits;
    }
}
