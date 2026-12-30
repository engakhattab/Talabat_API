using System.Net.Http.Headers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Delivery.API.Tests.Infrastructure;

/// <summary>One stored availability period, as the table holds it.</summary>
public sealed record StoredPeriod(
    DeliveryAgentStatus State,
    DateTime StartedAt,
    DateTime? LastSeenAt,
    DateTime? EndedAt);

/// <summary>Arranges agents and deliveries at the test clock's time, and reads the availability log back.</summary>
public static class AvailabilityArrangements
{
    /// <summary>A newly approved agent, who is Offline from the clock's current time.</summary>
    public static async Task<int> CreateApprovedAgentAsync(this CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var email = $"agent-{Guid.NewGuid():N}@test.com";
        var agent = User.Register(email, email, "Availability Agent");
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        var created = await users.CreateAsync(agent, "Password1!");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
        return agent.Id;
    }

    public static HttpClient CreateAgentClient(this CustomWebApplicationFactory factory, int agentId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, agentId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "DeliveryAgent");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "delivery.api");
        return client;
    }

    /// <summary>A delivery waiting for an agent, created at the clock's current time.</summary>
    public static async Task<int> CreatePendingDeliveryAsync(this CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var customerId = await db.Orders.Select(order => order.CustomerId).FirstAsync();
        var order = Order.CreateFromCheckout(
            customerId,
            restaurantId: 1,
            restaurantName: "Cairo Grill",
            [new CheckoutItemSnapshot(101, "Seeded item", new Money(50m), 1)],
            Address(),
            factory.Clock.UtcNow);
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        // A delivery exists only for an accepted order (design D3).
        var fulfillment = new OrderFulfillment(order.Id, 1, factory.Clock.UtcNow, TimeSpan.FromMinutes(10));
        fulfillment.Accept(1, factory.Clock.UtcNow);
        db.OrderFulfillments.Add(fulfillment);

        var delivery = new Talabat.Domain.Aggregates.DeliveryManagement.Delivery(
            order.Id, customerId, 1, "Cairo Grill", Address(), Address(), factory.Clock.UtcNow);
        db.Deliveries.Add(delivery);
        await db.SaveChangesAsync();
        return delivery.Id;
    }

    // A new value each time: EF Core tracks an owned value by its instance.
    private static DeliveryAddressSnapshot Address() => new("1 Test Street", "Cairo", "1");

    /// <summary>The agent's periods, oldest first.</summary>
    public static async Task<IReadOnlyList<StoredPeriod>> ReadPeriodsAsync(
        this CustomWebApplicationFactory factory, int agentId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Database
            .SqlQuery<StoredPeriod>($"""
                SELECT [State], [StartedAt], [LastSeenAt], [EndedAt]
                FROM [AvailabilityPeriods]
                WHERE [AgentId] = {agentId}
                ORDER BY [Id]
                """)
            .ToListAsync();
    }
}
