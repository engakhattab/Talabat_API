using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests.Infrastructure;

/// <summary>One entry as <c>GET /api/record</c> returns it, compared by value.</summary>
public sealed record RecordRow(
    DateTime OccurredAt,
    string Actor,
    int? ActorId,
    string Action,
    int? OrderId,
    int? DeliveryId,
    int? RestaurantId,
    int? PersonId,
    string? ReasonCode = null,
    string? Note = null);

/// <summary>Arranges Admins, orders and agents for the Record's tests, and reads the Record over HTTP.</summary>
public static class RecordArrangements
{
    public static HttpClient CreateClientFor(
        this AdminWebApplicationFactory factory, int subject, string? role = "Admin", string scope = "admin.api")
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, scope);
        if (role is not null) client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, role);
        return client;
    }

    /// <summary>The whole Record, newest first, read page by page.</summary>
    public static async Task<IReadOnlyList<RecordRow>> ReadRecordAsync(this HttpClient admin, string filter = "")
    {
        var rows = new List<RecordRow>();
        for (var page = 1; ; page++)
        {
            using var response = await admin.GetAsync($"/api/record?page={page}&pageSize=50&{filter}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var items = body.GetProperty("items").EnumerateArray().Select(ToRow).ToList();
            rows.AddRange(items);
            if (items.Count == 0 || rows.Count >= body.GetProperty("totalCount").GetInt32())
            {
                return rows;
            }
        }
    }

    public static RecordRow ToRow(JsonElement entry) => new(
        entry.GetProperty("occurredAt").GetDateTime(),
        entry.GetProperty("actor").GetString()!,
        Number(entry, "actorId"),
        entry.GetProperty("action").GetString()!,
        Number(entry, "orderId"),
        Number(entry, "deliveryId"),
        Number(entry, "restaurantId"),
        Number(entry, "personId"),
        entry.GetProperty("reasonCode").GetString(),
        entry.GetProperty("note").GetString());

    public static async Task<int> CreateAdminAsync(this AdminWebApplicationFactory factory, string fullName = "Second Admin")
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var email = $"admin-{Guid.NewGuid():N}@test.com";
        var admin = User.Register(email, email, fullName);
        Assert.True((await users.CreateAsync(admin, "Password1!")).Succeeded);
        db.Entry(admin).Property(user => user.UserType).CurrentValue = UserType.Admin;
        await db.SaveChangesAsync();
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        return admin.Id;
    }

    /// <summary>An approved agent who is online.</summary>
    public static async Task<int> CreateAvailableAgentAsync(
        this AdminWebApplicationFactory factory, string fullName = "Record Agent")
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var email = $"agent-{Guid.NewGuid():N}@test.com";
        var agent = User.Register(email, email, fullName);
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        Assert.True((await users.CreateAsync(agent, "Password1!")).Succeeded);
        return agent.Id;
    }

    public static async Task<int> CreateApplicantAsync(this AdminWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var email = $"applicant-{Guid.NewGuid():N}@test.com";
        var applicant = User.Register(email, email, "Record Applicant");
        applicant.SubmitDeliveryAgentApplication(VehicleType.Bike);
        Assert.True((await users.CreateAsync(applicant, "Password1!")).Succeeded);
        return applicant.Id;
    }

    /// <summary>An order awaiting the restaurant, placed at the clock's time.</summary>
    public static async Task<int> PlaceOrderAsync(this AdminWebApplicationFactory factory, int restaurantId = 1)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var placedAt = factory.Clock.UtcNow;
        var order = Order.CreateFromCheckout(
            factory.NonAdminUserId,
            restaurantId,
            restaurantName: restaurantId == 1 ? "Cairo Grill" : "Nile Pizza",
            [new CheckoutItemSnapshot(101, "Seeded item", new Money(50m), 1)],
            new DeliveryAddressSnapshot("Street", "Cairo", "10"),
            placedAt);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        db.OrderFulfillments.Add(
            new OrderFulfillment(order.Id, order.RestaurantId, placedAt, TimeSpan.FromMinutes(10)));
        await db.SaveChangesAsync();
        return order.Id;
    }

    /// <summary>Gives the order's delivery to the agent without a use case, so no claim is recorded.</summary>
    public static async Task ClaimWithoutRecordingAsync(
        this AdminWebApplicationFactory factory, int orderId, int agentId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var delivery = await db.Deliveries.SingleAsync(item => item.OrderId == orderId);
        var agent = await db.Users.SingleAsync(user => user.Id == agentId);
        new DeliveryAssignmentDomainService().Assign(delivery, agent, factory.Clock.UtcNow);
        await db.SaveChangesAsync();
    }

    public static async Task<int> DeliveryIdOfAsync(this AdminWebApplicationFactory factory, int orderId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Deliveries.Where(item => item.OrderId == orderId).Select(item => item.Id).SingleAsync();
    }

    public static async Task AssertOkAsync(this HttpClient admin, string url, object? body = null)
    {
        using var response = body is null
            ? await admin.PostAsync(url, null)
            : await admin.PostAsJsonAsync(url, body);
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"{url} answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static int? Number(JsonElement entry, string name) =>
        entry.GetProperty(name) is { ValueKind: JsonValueKind.Number } value ? value.GetInt32() : null;
}
