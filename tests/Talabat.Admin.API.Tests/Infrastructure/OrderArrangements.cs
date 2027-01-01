using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Common.Results;
using Talabat.Application.DeliveryAgents.AssignDelivery;
using Talabat.Application.DeliveryAgents.ProgressArrive;
using Talabat.Application.DeliveryAgents.ProgressDeliver;
using Talabat.Application.DeliveryAgents.ProgressFail;
using Talabat.Application.DeliveryAgents.ProgressOutForDelivery;
using Talabat.Application.DeliveryAgents.ProgressPickup;
using Talabat.Application.DeliveryAgents.ProgressRelease;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.AcceptOrder;
using Talabat.Application.Fulfillment.MarkReady;
using Talabat.Application.Fulfillment.StartPreparing;
using Talabat.Application.Ordering.CancelOrder;
using Talabat.Application.Ordering.GetOrderDetails;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests.Infrastructure;

/// <summary>
/// Moves orders through the lifecycle with the real use cases, one DI scope per step, as the customer and the Delivery
/// Agent. The Admin's steps are sent over HTTP (<see cref="RecordArrangements.AssertOkAsync"/>).
/// </summary>
public static class OrderArrangements
{
    public static async Task<TResult> RunAsync<THandler, TResult>(
        this AdminWebApplicationFactory factory, Func<THandler, Task<UseCaseResult<TResult>>> step)
        where THandler : notnull
    {
        using var scope = factory.Services.CreateScope();
        var result = await step(scope.ServiceProvider.GetRequiredService<THandler>());
        Assert.True(result.IsSuccess, $"{typeof(THandler).Name} failed: {result.Error?.Code} {result.Error?.Message}");
        return result.Value;
    }

    /// <summary>
    /// A new order of restaurant 1 whose delivery a new agent holds and has brought to <paramref name="stage"/>, all at
    /// the clock's time. Their app is open. The restaurant takes its own steps, so no Admin touches the order.
    /// </summary>
    public static async Task<(int OrderId, int AgentId)> OrderWithAgentAsync(
        this AdminWebApplicationFactory factory,
        DeliveryStatus stage = DeliveryStatus.PickedUp,
        string agentName = "Road Agent")
    {
        Assert.InRange(stage, DeliveryStatus.Assigned, DeliveryStatus.OutForDelivery);

        var orderId = await factory.PlaceOrderAsync();
        await factory.RunAsync<AcceptOrderHandler, AcceptedOrder>(
            handler => handler.Handle(new AcceptOrderCommand(orderId, new FulfillmentActor.Restaurant(1))));
        var agentId = await factory.CreateSeenAgentAsync(agentName);
        await factory.ClaimAsync(orderId, agentId);

        if (stage >= DeliveryStatus.ArrivedAtRestaurant)
        {
            await factory.ArriveAsync(orderId, agentId);
        }

        if (stage >= DeliveryStatus.PickedUp)
        {
            await factory.KitchenStartsPreparingAsync(orderId);
            await factory.RunAsync<MarkReadyHandler, ReadyOrder>(
                handler => handler.Handle(new MarkReadyCommand(orderId, new FulfillmentActor.Restaurant(1))));
            await factory.PickUpAsync(orderId, agentId);
        }

        if (stage == DeliveryStatus.OutForDelivery)
        {
            await factory.GoOutForDeliveryAsync(orderId, agentId);
        }

        return (orderId, agentId);
    }

    /// <summary>Restaurant 1 starts preparing the order.</summary>
    public static Task KitchenStartsPreparingAsync(this AdminWebApplicationFactory factory, int orderId) =>
        factory.RunAsync<StartPreparingHandler, PreparingOrder>(
            handler => handler.Handle(new StartPreparingCommand(orderId, new FulfillmentActor.Restaurant(1))));

    public static async Task ClaimAsync(this AdminWebApplicationFactory factory, int orderId, int agentId)
    {
        var deliveryId = await factory.DeliveryIdOfAsync(orderId);
        await factory.RunAsync<AssignDeliveryAgentHandler, int>(
            handler => handler.Handle(new AssignDeliveryCommand(deliveryId, agentId)));
    }

    public static async Task ArriveAsync(this AdminWebApplicationFactory factory, int orderId, int agentId)
    {
        var deliveryId = await factory.DeliveryIdOfAsync(orderId);
        await factory.RunAsync<ArrivedAtRestaurantHandler, int>(
            handler => handler.Handle(new ArrivedAtRestaurantCommand(deliveryId, agentId)));
    }

    public static async Task PickUpAsync(this AdminWebApplicationFactory factory, int orderId, int agentId)
    {
        var deliveryId = await factory.DeliveryIdOfAsync(orderId);
        await factory.RunAsync<PickUpOrderHandler, int>(
            handler => handler.Handle(new PickUpOrderCommand(deliveryId, agentId)));
    }

    public static async Task GoOutForDeliveryAsync(
        this AdminWebApplicationFactory factory, int orderId, int agentId)
    {
        var deliveryId = await factory.DeliveryIdOfAsync(orderId);
        await factory.RunAsync<OutForDeliveryHandler, int>(
            handler => handler.Handle(new OutForDeliveryCommand(deliveryId, agentId)));
    }

    public static async Task DeliverAsync(this AdminWebApplicationFactory factory, int orderId, int agentId)
    {
        var deliveryId = await factory.DeliveryIdOfAsync(orderId);
        await factory.RunAsync<DeliverOrderHandler, int>(
            handler => handler.Handle(new DeliverOrderCommand(deliveryId, agentId)));
    }

    public static async Task FailAsync(
        this AdminWebApplicationFactory factory,
        int orderId,
        int agentId,
        FulfillmentReasonCode reasonCode = FulfillmentReasonCode.CustomerUnreachable,
        string? note = null)
    {
        var deliveryId = await factory.DeliveryIdOfAsync(orderId);
        await factory.RunAsync<FailDeliveryHandler, int>(
            handler => handler.Handle(new FailDeliveryCommand(deliveryId, agentId, reasonCode, note)));
    }

    public static async Task ReleaseAsync(this AdminWebApplicationFactory factory, int orderId, int agentId)
    {
        var deliveryId = await factory.DeliveryIdOfAsync(orderId);
        await factory.RunAsync<ReleaseDeliveryHandler, ReleasedDelivery>(
            handler => handler.Handle(new ReleaseDeliveryCommand.ByAgent(deliveryId, agentId)));
    }

    public static Task CancelAsCustomerAsync(
        this AdminWebApplicationFactory factory,
        int customerId,
        int orderId,
        FulfillmentReasonCode? reasonCode = null,
        string? note = null) =>
        factory.RunAsync<CancelOrderHandler, CancelledOrder>(
            handler => handler.Handle(new CancelOrderCommand(customerId, orderId, reasonCode, note)));

    /// <summary>An order of restaurant 1 awaiting it, with these dishes, placed at the clock's time.</summary>
    public static Task<int> PlaceOrderForAsync(
        this AdminWebApplicationFactory factory,
        int customerId,
        params (int ProductId, string Name, decimal UnitPrice, int Quantity)[] dishes) =>
        factory.PlaceOrderAsync(customerId, restaurantId: 1, dishes);

    /// <summary>An order awaiting its restaurant, placed at the clock's time.</summary>
    public static async Task<int> PlaceOrderAsync(
        this AdminWebApplicationFactory factory,
        int customerId,
        int restaurantId,
        IEnumerable<(int ProductId, string Name, decimal UnitPrice, int Quantity)> dishes)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var placedAt = factory.Clock.UtcNow;
        var order = Order.CreateFromCheckout(
            customerId,
            restaurantId,
            restaurantName: restaurantId == 1 ? "Cairo Grill" : "Nile Pizza",
            dishes.Select(dish =>
                new CheckoutItemSnapshot(dish.ProductId, dish.Name, new Money(dish.UnitPrice), dish.Quantity)),
            new DeliveryAddressSnapshot("9 Nile Street", "Giza", "12B", "3"),
            placedAt);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        db.OrderFulfillments.Add(
            new OrderFulfillment(order.Id, order.RestaurantId, placedAt, TimeSpan.FromMinutes(10)));
        await db.SaveChangesAsync();
        return order.Id;
    }

    /// <summary>Gives the user the number and returns their email.</summary>
    public static async Task<string> SetPhoneNumberAsync(
        this AdminWebApplicationFactory factory, int userId, string phoneNumber)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var user = await db.Users.SingleAsync(item => item.Id == userId);
        user.SetPhoneNumber(phoneNumber);
        await db.SaveChangesAsync();
        return user.Email!;
    }

    /// <summary>The status the customer is told for their order.</summary>
    public static async Task<string> CustomerStatusAsync(
        this AdminWebApplicationFactory factory, int customerId, int orderId) =>
        (await factory.RunAsync<GetOrderDetailsHandler, Application.Ordering.Models.OrderDetails>(
            handler => handler.Handle(new GetOrderDetailsQuery(customerId, orderId)))).Status.ToString();

    public static async Task<int> CreateCustomerAsync(
        this AdminWebApplicationFactory factory, string fullName, string? phoneNumber = null, string? email = null)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        email ??= $"customer-{Guid.NewGuid():N}@test.com";
        var customer = User.Register(email, email, fullName);
        customer.SetPhoneNumber(phoneNumber);
        Assert.True((await users.CreateAsync(customer, "Password1!")).Succeeded);
        return customer.Id;
    }

    public static async Task<JsonElement> GetJsonAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"{url} answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
