using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;
using Talabat.RestaurantOwner.API.Tests.Infrastructure;
using Talabat.Tests.Shared;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// Spec 013 "Fulfillment commands", user stories 23–32, issue #74: the owner drives the order lifecycle through the
/// existing fulfillment use cases, acting as the restaurant. The lifecycle rules themselves (transition table, reason
/// lists D13, cancellation matrix D7, RowVersion conflicts) are the Admin's; these tests prove the owner reaches them
/// unchanged, only on their own restaurant's orders, and is recorded as the restaurant.
/// </summary>
public sealed class OwnerOrderCommandsTests : IClassFixture<OwnerWebApplicationFactory>
{
    private static readonly DateTime Base = OwnerWebApplicationFactory.FixedUtcNow.AddHours(-3);

    private static readonly object KitchenIssue = new { reasonCode = "KitchenIssue" };
    private static readonly object ItemsUnavailable = new { reasonCode = "ItemsUnavailable" };

    private readonly OwnerWebApplicationFactory _factory;

    public OwnerOrderCommandsTests(OwnerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // ---- Accept ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_accepts_an_awaiting_order_and_its_delivery_is_offered_to_agents()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsync(Url(orderId, "accept"), null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("orderId").GetInt32());
        Assert.Equal("Accepted", body.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal(OwnerWebApplicationFactory.FixedUtcNow, body.GetProperty("acceptedAt").GetDateTime().ToUniversalTime());
        var delivery = await ReadDeliveryAsync(orderId);
        Assert.NotNull(delivery);
        Assert.Equal(delivery.Id, body.GetProperty("deliveryId").GetInt32());
        Assert.Equal(DeliveryStatus.PendingAssignment, delivery.Status);
        Assert.Equal(OrderFulfillmentStatus.Accepted, (await ReadFulfillmentAsync(orderId)).Status);
    }

    /// <summary>P8-T2: the Record holds Admin actions; a Restaurant Owner's own step is not one.</summary>
    [Fact]
    public async Task An_owners_accept_is_not_recorded()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        var response = await client.PostAsync(Url(orderId, "accept"), null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await StoredEntry.ReadOfOrderAsync(_factory.Services, orderId));
    }

    [Fact]
    public async Task Accepting_an_already_accepted_order_returns_409()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.Accepted);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsync(Url(orderId, "accept"), null);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "InvalidOrderFulfillmentStatusTransitionException");
    }

    // D12 / user story 30: a write that loses to a concurrent writer is 409 ConcurrencyConflict, not 500, and leaves
    // the order as it was. A stray delivery already holding the order stands in for the concurrent writer (prior art:
    // the Admin acceptance test): the acceptance's delivery insert then fails the way a RowVersion race does.
    [Fact]
    public async Task Accept_that_loses_a_write_conflict_returns_409_concurrency_conflict()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        await InsertStrayDeliveryAsync(orderId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsync(Url(orderId, "accept"), null);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "ConcurrencyConflict");
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, (await ReadFulfillmentAsync(orderId)).Status);
    }

    // ---- Reject ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_rejects_an_awaiting_order_with_a_rejection_reason_and_note()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(
            Url(orderId, "reject"), new { reasonCode = "RestaurantBusy", note = "  Friday rush.  " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("orderId").GetInt32());
        Assert.Equal("Rejected", body.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal("RestaurantBusy", body.GetProperty("reasonCode").GetString());
        Assert.Equal(OwnerWebApplicationFactory.FixedUtcNow, body.GetProperty("rejectedAt").GetDateTime().ToUniversalTime());
        var fulfillment = await ReadFulfillmentAsync(orderId);
        Assert.Equal(OrderFulfillmentStatus.Rejected, fulfillment.Status);
        Assert.Equal(FulfillmentReasonCode.RestaurantBusy, fulfillment.ReasonCode);
        Assert.Equal("Friday rush.", fulfillment.ReasonNote);
        Assert.Null(fulfillment.CancelledBy);
    }

    // D13 / user story 29: KitchenIssue belongs to the restaurant-cancel list, not to reject.
    [Theory]
    [InlineData("KitchenIssue")]
    [InlineData("RestaurantRequested")]
    [InlineData("ChangedMind")]
    public async Task Reject_with_another_actions_reason_code_returns_400(string reasonCode)
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "reject"), new { reasonCode });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ReasonCodeNotAllowedException");
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, (await ReadFulfillmentAsync(orderId)).Status);
    }

    [Fact]
    public async Task Reject_with_Other_and_no_note_returns_400()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "reject"), new { reasonCode = "Other", note = "   " });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ReasonNoteRequiredException");
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, (await ReadFulfillmentAsync(orderId)).Status);
    }

    [Fact]
    public async Task Reject_with_a_note_over_500_characters_returns_400()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(
            Url(orderId, "reject"), new { reasonCode = "Other", note = new string('x', 501) });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ReasonNoteTooLongException");
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, (await ReadFulfillmentAsync(orderId)).Status);
    }

    [Fact]
    public async Task Rejecting_an_accepted_order_returns_409()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.Accepted);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "reject"), ItemsUnavailable);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "InvalidOrderFulfillmentStatusTransitionException");
        Assert.Equal(OrderFulfillmentStatus.Accepted, (await ReadFulfillmentAsync(orderId)).Status);
    }

    // ---- Start preparing and mark ready ------------------------------------------------------------------------

    [Fact]
    public async Task Owner_starts_preparing_an_accepted_order()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.Accepted);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsync(Url(orderId, "start-preparing"), null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("orderId").GetInt32());
        Assert.Equal("Preparing", body.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal(OwnerWebApplicationFactory.FixedUtcNow, body.GetProperty("preparingAt").GetDateTime().ToUniversalTime());
        Assert.Equal(OrderFulfillmentStatus.Preparing, (await ReadFulfillmentAsync(orderId)).Status);
    }

    [Fact]
    public async Task Owner_marks_a_preparing_order_ready_for_pickup()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.Preparing);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsync(Url(orderId, "mark-ready"), null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("orderId").GetInt32());
        Assert.Equal("ReadyForPickup", body.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal(OwnerWebApplicationFactory.FixedUtcNow, body.GetProperty("readyAt").GetDateTime().ToUniversalTime());
        Assert.Equal(OrderFulfillmentStatus.ReadyForPickup, (await ReadFulfillmentAsync(orderId)).Status);
    }

    // User story 28: the transition table is the Admin's, so an order awaiting the restaurant cannot jump ahead.
    [Theory]
    [InlineData("start-preparing")]
    [InlineData("mark-ready")]
    public async Task Kitchen_step_on_an_order_awaiting_the_restaurant_returns_409(string action)
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsync(Url(orderId, action), null);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "InvalidOrderFulfillmentStatusTransitionException");
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, (await ReadFulfillmentAsync(orderId)).Status);
    }

    // ---- Cancel ------------------------------------------------------------------------------------------------

    // D7 / user story 27: after acceptance the restaurant may cancel until the Hand-over; the delivery is cancelled
    // and the claimed Delivery Agent becomes Available, all in the handler's one transaction.
    [Fact]
    public async Task Owner_cancels_a_claimed_order_cancelling_its_delivery_and_freeing_the_agent()
    {
        var agentId = await _factory.CreateAgentAsync();
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AcceptedAndClaimed, agentId);
        Assert.Equal(DeliveryAgentStatus.Busy, await ReadAgentStatusAsync(agentId));
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(
            Url(orderId, "cancel"), new { reasonCode = "KitchenIssue", note = "The oven failed." });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("orderId").GetInt32());
        Assert.Equal("Cancelled", body.GetProperty("fulfillmentStatus").GetString());
        Assert.Equal("Restaurant", body.GetProperty("cancelledBy").GetString());
        Assert.Equal("KitchenIssue", body.GetProperty("reasonCode").GetString());
        Assert.Equal(OwnerWebApplicationFactory.FixedUtcNow, body.GetProperty("cancelledAt").GetDateTime().ToUniversalTime());

        var fulfillment = await ReadFulfillmentAsync(orderId);
        Assert.Equal(OrderFulfillmentStatus.Cancelled, fulfillment.Status);
        Assert.Equal(CancellationActor.Restaurant, fulfillment.CancelledBy);
        Assert.Equal("The oven failed.", fulfillment.ReasonNote);
        var delivery = await ReadDeliveryAsync(orderId);
        Assert.Equal(DeliveryStatus.Cancelled, delivery!.Status);
        Assert.Equal(DeliveryAgentStatus.Available, await ReadAgentStatusAsync(agentId));
    }

    [Theory]
    [InlineData(OrderStage.Preparing)]
    [InlineData(OrderStage.ReadyForPickup)]
    public async Task Owner_cancels_a_preparing_or_ready_order_without_an_agent(OrderStage stage)
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(stage);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "cancel"), ItemsUnavailable);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(OrderFulfillmentStatus.Cancelled, (await ReadFulfillmentAsync(orderId)).Status);
        Assert.Equal(DeliveryStatus.Cancelled, (await ReadDeliveryAsync(orderId))!.Status);
    }

    // D7: before acceptance the restaurant rejects; it does not cancel.
    [Fact]
    public async Task Cancelling_an_order_awaiting_the_restaurant_returns_409()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.AwaitingRestaurant);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "cancel"), KitchenIssue);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "InvalidOrderFulfillmentStatusTransitionException");
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, (await ReadFulfillmentAsync(orderId)).Status);
    }

    // D7 / user story 32: after pickup, problems go through delivery failure.
    [Fact]
    public async Task Cancelling_after_the_hand_over_returns_409_order_no_longer_cancellable()
    {
        var agentId = await _factory.CreateAgentAsync();
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.HandedOver, agentId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "cancel"), KitchenIssue);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "OrderNoLongerCancellable");
        Assert.Equal(OrderFulfillmentStatus.HandedOver, (await ReadFulfillmentAsync(orderId)).Status);
        Assert.Equal(DeliveryStatus.PickedUp, (await ReadDeliveryAsync(orderId))!.Status);
        Assert.Equal(DeliveryAgentStatus.Busy, await ReadAgentStatusAsync(agentId));
    }

    // D13: restaurant cancel accepts only ItemsUnavailable, KitchenIssue and Other.
    [Theory]
    [InlineData("RestaurantRequested")]
    [InlineData("RestaurantBusy")]
    [InlineData("ChangedMind")]
    [InlineData("CustomerUnreachable")]
    public async Task Cancel_with_another_actions_reason_code_returns_400(string reasonCode)
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.Accepted);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "cancel"), new { reasonCode });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ReasonCodeNotAllowedException");
        Assert.Equal(OrderFulfillmentStatus.Accepted, (await ReadFulfillmentAsync(orderId)).Status);
    }

    [Fact]
    public async Task Cancel_without_a_reason_code_returns_400()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.Accepted);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "cancel"), new { note = "No code." });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ReasonCodeRequiredException");
        Assert.Equal(OrderFulfillmentStatus.Accepted, (await ReadFulfillmentAsync(orderId)).Status);
    }

    [Fact]
    public async Task Cancel_with_Other_and_no_note_returns_400()
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(OrderStage.Accepted);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsJsonAsync(Url(orderId, "cancel"), new { reasonCode = "Other" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ReasonNoteRequiredException");
        Assert.Equal(OrderFulfillmentStatus.Accepted, (await ReadFulfillmentAsync(orderId)).Status);
    }

    // ---- Recorded actor ----------------------------------------------------------------------------------------

    // User story 31: the owner's cancel is the restaurant's; an Admin's cancel of the same restaurant's order is still
    // recorded as Admin. Both are read back through the owner's own history.
    [Fact]
    public async Task History_records_owner_cancels_as_restaurant_and_admin_cancels_as_admin()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId);
        var productId = await _factory.CreateProductAsync(restaurantId, "Test dish", 40m);
        var customerId = await _factory.CreateCustomerAsync();
        var ownerCancelled = await _factory.PlaceOrderAsync(restaurantId, customerId, Base, OrderStage.Accepted, productId);
        var adminCancelled = await _factory.PlaceOrderAsync(restaurantId, customerId, Base.AddMinutes(1), OrderStage.Accepted, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using (var ownerCancel = await client.PostAsJsonAsync(Url(ownerCancelled, "cancel"), KitchenIssue))
        {
            Assert.Equal(HttpStatusCode.OK, ownerCancel.StatusCode);
        }

        await CancelAsAdminAsync(adminCancelled);

        using var history = await client.GetAsync($"/api/owner/restaurants/{restaurantId}/orders/history");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var items = (await history.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray()
            .ToDictionary(item => item.GetProperty("id").GetInt32());
        Assert.Equal("Restaurant", items[ownerCancelled].GetProperty("cancelledBy").GetString());
        Assert.Equal("KitchenIssue", items[ownerCancelled].GetProperty("reasonCode").GetString());
        Assert.Equal("Admin", items[adminCancelled].GetProperty("cancelledBy").GetString());
        Assert.Equal("RestaurantRequested", items[adminCancelled].GetProperty("reasonCode").GetString());
    }

    // ---- Ownership ---------------------------------------------------------------------------------------------

    public static TheoryData<string, OrderStage> EveryCommand => new()
    {
        { "accept", OrderStage.AwaitingRestaurant },
        { "reject", OrderStage.AwaitingRestaurant },
        { "start-preparing", OrderStage.Accepted },
        { "mark-ready", OrderStage.Preparing },
        { "cancel", OrderStage.Accepted }
    };

    // User story 20 / spec "every command is scoped to the caller's restaurants": another owner's order is not
    // found, with the same body as a missing order, and is left exactly as it was.
    [Theory]
    [MemberData(nameof(EveryCommand))]
    public async Task Command_on_another_owners_order_returns_404_and_changes_nothing(string action, OrderStage stage)
    {
        var (_, foreignOrderId) = await ArrangeOrderAsync(stage);
        var callerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        await _factory.CreateRestaurantAsync(callerId);
        using var client = _factory.CreateAuthenticatedClient(callerId);
        var before = await ReadFulfillmentAsync(foreignOrderId);

        using var response = await SendAsync(client, action, foreignOrderId);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "OrderNotFound");
        var after = await ReadFulfillmentAsync(foreignOrderId);
        Assert.Equal(before.Status, after.Status);
        Assert.Equal(before.RowVersion, after.RowVersion);
    }

    [Theory]
    [MemberData(nameof(EveryCommand))]
    public async Task Command_on_a_missing_order_returns_404(string action, OrderStage stage)
    {
        _ = stage;
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        await _factory.CreateRestaurantAsync(ownerId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await SendAsync(client, action, int.MaxValue);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "OrderNotFound");
    }

    // ---- Access ------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(EveryCommand))]
    public async Task Command_is_refused_without_a_token_or_after_the_capability_is_revoked(string action, OrderStage stage)
    {
        var (ownerId, orderId) = await ArrangeOrderAsync(stage);
        var before = await ReadFulfillmentAsync(orderId);
        using var anonymous = _factory.CreateClient();
        using var wrongScope = _factory.CreateAuthenticatedClient(ownerId, scope: "admin.api");

        using (var unauthenticated = await SendAsync(anonymous, action, orderId))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        using (var noScope = await SendAsync(wrongScope, action, orderId))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noScope.StatusCode);
        }

        await _factory.SetCapabilitiesAsync(ownerId, UserType.Customer);
        using var revokedClient = _factory.CreateAuthenticatedClient(ownerId);
        using (var revoked = await SendAsync(revokedClient, action, orderId))
        {
            Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        }

        Assert.Equal(before.RowVersion, (await ReadFulfillmentAsync(orderId)).RowVersion);
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static string Url(int orderId, string action) => $"/api/owner/orders/{orderId}/{action}";

    /// <summary>Sends <paramref name="action"/> with a body that is valid for it, so only access or ownership can refuse.</summary>
    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string action, int orderId) => action switch
    {
        "reject" => client.PostAsJsonAsync(Url(orderId, action), ItemsUnavailable),
        "cancel" => client.PostAsJsonAsync(Url(orderId, action), KitchenIssue),
        _ => client.PostAsync(Url(orderId, action), null)
    };

    /// <summary>An owner with one restaurant, and one order of it walked to <paramref name="stage"/>.</summary>
    private async Task<(int OwnerId, int OrderId)> ArrangeOrderAsync(OrderStage stage, int? agentId = null)
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId);
        var productId = await _factory.CreateProductAsync(restaurantId, "Test dish", 40m);
        var customerId = await _factory.CreateCustomerAsync();
        var orderId = await _factory.PlaceOrderAsync(restaurantId, customerId, Base, stage, productId, agentId);
        return (ownerId, orderId);
    }

    private async Task CancelAsAdminAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var adminId = await _factory.CreateUserAsync(UserType.Admin);
        var handler = scope.ServiceProvider.GetRequiredService<CancelFulfillmentHandler>();
        var result = await handler.Handle(new CancelFulfillmentCommand(
            orderId, new FulfillmentActor.Admin(adminId), FulfillmentReasonCode.RestaurantRequested, null));
        Assert.True(result.IsSuccess);
    }

    private async Task InsertStrayDeliveryAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var order = await db.Orders.SingleAsync(item => item.Id == orderId);
        db.Deliveries.Add(new Delivery(
            order.Id,
            order.CustomerId,
            order.RestaurantId,
            "Stray",
            new DeliveryAddressSnapshot("Stray Pickup", "Cairo", "1"),
            new DeliveryAddressSnapshot("Stray Drop-off", "Cairo", "2"),
            Base));
        await db.SaveChangesAsync();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
    }

    private async Task<OrderFulfillment> ReadFulfillmentAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.OrderFulfillments.AsNoTracking().SingleAsync(item => item.OrderId == orderId);
    }

    private async Task<Delivery?> ReadDeliveryAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(item => item.OrderId == orderId);
    }

    private async Task<DeliveryAgentStatus?> ReadAgentStatusAsync(int agentId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == agentId)
            .Select(user => user.DeliveryAgentStatus)
            .SingleAsync();
    }
}
