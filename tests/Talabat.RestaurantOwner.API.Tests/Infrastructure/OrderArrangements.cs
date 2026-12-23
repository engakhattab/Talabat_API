using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;

namespace Talabat.RestaurantOwner.API.Tests.Infrastructure;

/// <summary>Where an arranged order is left in its lifecycle (fulfillment × delivery), reached by real transitions.</summary>
public enum OrderStage
{
    AwaitingRestaurant,
    Accepted,
    AcceptedAndClaimed,
    Preparing,
    ReadyForPickup,
    ReadyAndClaimed,
    HandedOver,
    Rejected,
    CancelledByCustomer,
    CancelledByRestaurant
}

public sealed record OrderLine(int ProductId, string ProductName, decimal UnitPrice, int Quantity);

/// <summary>
/// Arranges orders the way the platform makes them (prior art: the Admin order tests): checkout's order and
/// fulfillment, acceptance's delivery, an agent's claim and the pickup hand-over, each through the domain transitions,
/// so the reads under test see the same rows production would write.
/// </summary>
public static class OrderArrangements
{
    public const string RejectNote = "Out of koshari rice today.";
    public const string CustomerCancelNote = "Ordered the wrong size.";
    public const string RestaurantCancelNote = "The grill broke down.";

    public static async Task<int> CreateProductAsync(
        this OwnerWebApplicationFactory factory, int restaurantId, string name, decimal price)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = await db.Restaurants.Include("_products").SingleAsync(r => r.Id == restaurantId);
        var product = restaurant.AddProduct(name, "Made by a test.", new Money(price), null);
        await db.SaveChangesAsync();
        return product.Id;
    }

    /// <summary>A stored user with personal data an owner must never see: email, phone and a multi-word full name.</summary>
    public static async Task<int> CreatePersonAsync(
        this OwnerWebApplicationFactory factory, string fullName, string email, string phone, bool asAgent = false)
    {
        _ = factory.Services;
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = User.Register(email, email, fullName);
        user.SetPhoneNumber(phone);
        if (asAgent)
        {
            user.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
            user.ApproveDeliveryAgentApplication();
            user.GoOnline();
        }

        var created = await users.CreateAsync(user, "Password1!");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        return user.Id;
    }

    public static async Task SoftDeleteUserAsync(this OwnerWebApplicationFactory factory, int userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.SoftDelete(OwnerWebApplicationFactory.FixedUtcNow, "test");
        await db.SaveChangesAsync();
    }

    /// <summary>Soft-deletes the order with its fulfillment and delivery (no production path does this yet).</summary>
    public static async Task SoftDeleteOrderAsync(this OwnerWebApplicationFactory factory, int orderId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        (await db.Orders.SingleAsync(o => o.Id == orderId)).SoftDelete(OwnerWebApplicationFactory.FixedUtcNow, "test");
        (await db.OrderFulfillments.SingleAsync(f => f.OrderId == orderId)).SoftDelete(OwnerWebApplicationFactory.FixedUtcNow, "test");
        if (await db.Deliveries.SingleOrDefaultAsync(d => d.OrderId == orderId) is { } delivery)
        {
            delivery.SoftDelete(OwnerWebApplicationFactory.FixedUtcNow, "test");
        }

        await db.SaveChangesAsync();
    }

    public static Task<int> CreateAgentAsync(this OwnerWebApplicationFactory factory, string fullName = "Agent Test Person") =>
        factory.CreatePersonAsync(fullName, $"agent-{Guid.NewGuid():N}@test.com", "+201000000001", asAgent: true);

    public static Task<int> CreateCustomerAsync(this OwnerWebApplicationFactory factory, string fullName = "Customer Test Person") =>
        factory.CreatePersonAsync(fullName, $"customer-{Guid.NewGuid():N}@test.com", "+201000000002");

    /// <summary>
    /// Places an order at <paramref name="placedAt"/> and walks it to <paramref name="stage"/>. Claimed and handed-over
    /// stages need <paramref name="agentId"/> (a fresh, available agent). <paramref name="acceptanceWindow"/> is the
    /// configurable window the Acceptance Deadline is stored from; 10 minutes, the platform's default, when omitted.
    /// </summary>
    public static async Task<int> PlaceOrderAsync(
        this OwnerWebApplicationFactory factory,
        int restaurantId,
        int customerId,
        DateTime placedAt,
        OrderStage stage,
        IReadOnlyList<OrderLine> lines,
        int? agentId = null,
        DeliveryAddressSnapshot? deliveryAddress = null,
        TimeSpan? acceptanceWindow = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = await db.Restaurants.AsNoTracking().SingleAsync(r => r.Id == restaurantId);

        var order = Order.CreateFromCheckout(
            customerId,
            restaurantId,
            restaurant.Name,
            lines.Select(l => new CheckoutItemSnapshot(l.ProductId, l.ProductName, new Money(l.UnitPrice), l.Quantity)),
            deliveryAddress ?? new DeliveryAddressSnapshot("7 Customer Street", "Giza", "7", "3"),
            placedAt);
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        var fulfillment = new OrderFulfillment(order.Id, restaurantId, placedAt, acceptanceWindow ?? TimeSpan.FromMinutes(10));
        db.OrderFulfillments.Add(fulfillment);
        var at = placedAt;
        DateTime Next() => at = at.AddSeconds(1);

        switch (stage)
        {
            case OrderStage.AwaitingRestaurant:
                break;
            case OrderStage.Rejected:
                fulfillment.Reject(restaurantId, FulfillmentReasonCode.ItemsUnavailable, RejectNote, Next());
                break;
            case OrderStage.CancelledByCustomer:
                fulfillment.CancelByCustomer(FulfillmentReasonCode.OrderedByMistake, CustomerCancelNote, Next());
                break;
            default:
                fulfillment.Accept(restaurantId, Next());
                var delivery = new Delivery(
                    order.Id,
                    customerId,
                    restaurantId,
                    restaurant.Name,
                    new DeliveryAddressSnapshot(
                        restaurant.PickupAddress.Street,
                        restaurant.PickupAddress.City,
                        restaurant.PickupAddress.BuildingNumber,
                        restaurant.PickupAddress.Floor),
                    order.DeliveryAddress,
                    at);
                db.Deliveries.Add(delivery);
                await AdvanceAcceptedAsync(db, fulfillment, delivery, stage, agentId, Next);
                break;
        }

        await db.SaveChangesAsync();
        return order.Id;
    }

    public static Task<int> PlaceOrderAsync(
        this OwnerWebApplicationFactory factory,
        int restaurantId,
        int customerId,
        DateTime placedAt,
        OrderStage stage,
        int productId,
        int? agentId = null) =>
        factory.PlaceOrderAsync(
            restaurantId, customerId, placedAt, stage, [new OrderLine(productId, "Test dish", 40m, 1)], agentId);

    private static async Task AdvanceAcceptedAsync(
        TalabatDbContext db,
        OrderFulfillment fulfillment,
        Delivery delivery,
        OrderStage stage,
        int? agentId,
        Func<DateTime> next)
    {
        var restaurantId = fulfillment.RestaurantId;

        async Task<User> ClaimAsync()
        {
            var agent = await db.Users.SingleAsync(u => u.Id == agentId!.Value);
            new DeliveryAssignmentDomainService().Assign(delivery, agent, next());
            return agent;
        }

        switch (stage)
        {
            case OrderStage.Accepted:
                return;
            case OrderStage.AcceptedAndClaimed:
                await ClaimAsync();
                return;
            case OrderStage.Preparing:
                fulfillment.StartPreparing(restaurantId, next());
                return;
            case OrderStage.ReadyForPickup:
                fulfillment.MarkReady(restaurantId, next());
                return;
            case OrderStage.ReadyAndClaimed:
                fulfillment.MarkReady(restaurantId, next());
                await ClaimAsync();
                return;
            case OrderStage.HandedOver:
                fulfillment.MarkReady(restaurantId, next());
                var agent = await ClaimAsync();
                delivery.MarkArrivedAtRestaurant(agent.Id, next());
                var pickedUpAt = next();
                delivery.MarkPickedUp(agent.Id, pickedUpAt);
                fulfillment.HandOver(restaurantId, pickedUpAt);
                return;
            case OrderStage.CancelledByRestaurant:
                fulfillment.CancelByRestaurant(restaurantId, FulfillmentReasonCode.KitchenIssue, RestaurantCancelNote, next());
                new DeliveryAssignmentDomainService().CancelDelivery(delivery, null, next());
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(stage), stage, null);
        }
    }
}
