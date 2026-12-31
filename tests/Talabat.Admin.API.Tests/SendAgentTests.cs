using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.StartPreparing;
using Talabat.Domain.Aggregates.Users;
using Talabat.Tests.Shared;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T5a, spec 014 "Acting for others": an Admin sends a Delivery Agent to a delivery, or swaps one for another in one
/// step, over <c>POST /api/orders/{id}/send-agent</c>.
/// </summary>
public sealed class SendAgentTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public SendAgentTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Fact]
    public async Task Sending_an_agent_gives_them_the_delivery_makes_them_busy_and_is_recorded()
    {
        var (adminId, admin) = await AdminAsync("Nadia Adel");
        var orderId = await AcceptedOrderAsync();
        var agentId = await _factory.CreateSeenAgentAsync("Dalia Magdy");
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);

        MoveClockTo(minute: 3);
        using var response = await SendAsync(admin, orderId, agentId);

        var sent = await AssertOkAsync(response);
        Assert.Equal(
            ["agentId", "deliveryId", "deliveryStatus", "orderId", "releasedAgentId"],
            sent.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            (orderId, deliveryId, agentId, "Assigned"),
            (
                sent.GetProperty("orderId").GetInt32(),
                sent.GetProperty("deliveryId").GetInt32(),
                sent.GetProperty("agentId").GetInt32(),
                sent.GetProperty("deliveryStatus").GetString()!));
        Assert.Equal(JsonValueKind.Null, sent.GetProperty("releasedAgentId").ValueKind);
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal("Dalia Magdy", order.GetProperty("agent").GetProperty("fullName").GetString());
        Assert.Equal(At(3), order.GetProperty("delivery").GetProperty("assignedAt").GetDateTime());
        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(agentId));
        Assert.Equal(
            new RecordRow(At(3), "Admin", adminId, "AgentSent", orderId, deliveryId, 1, agentId),
            Assert.Single(await admin.ReadRecordAsync($"orderId={orderId}"), entry => entry.Action != "OrderAccepted"));
    }

    [Theory]
    [InlineData(false, "AgentNotSeenRecently")]
    [InlineData(true, "AgentNotAvailableException")]
    public async Task An_agent_who_stopped_qualifying_after_the_list_was_read_is_refused(
        bool wentOffline, string errorCode)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await AcceptedOrderAsync();
        var agentId = await _factory.CreateSeenAgentAsync();
        var offered = await admin.GetJsonAsync("/api/agents?free=true&pageSize=50");
        Assert.Contains(
            offered.GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetInt32() == agentId);

        if (wentOffline)
        {
            await _factory.GoOfflineAsync(agentId);
        }
        else
        {
            // Seen at 1.
            _factory.Clock.Set(At(16).AddTicks(1));
        }

        await AssertRefusedAsync(admin, orderId, HttpStatusCode.Conflict, errorCode, agentId);
    }

    [Fact]
    public async Task An_agent_an_admin_freed_and_nobody_has_seen_since_is_refused()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (firstOrderId, agentId) = await ClaimedOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{firstOrderId}/release-agent");
        var orderId = await AcceptedOrderAsync();

        await AssertRefusedAsync(admin, orderId, HttpStatusCode.Conflict, "AgentNotSeenRecently", agentId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_busy_or_suspended_agent_is_refused(bool suspended)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        int agentId;
        if (suspended)
        {
            agentId = await _factory.CreateSeenAgentAsync();
            await admin.AssertOkAsync(
                $"/api/delivery-agent-applications/{agentId}/suspend", new { note = "Missed three pickups" });
        }
        else
        {
            (_, agentId) = await ClaimedOrderAsync();
        }

        var orderId = await AcceptedOrderAsync();

        await AssertRefusedAsync(admin, orderId, HttpStatusCode.Conflict, "AgentNotAvailableException", agentId);
    }

    [Theory]
    [InlineData("unknown order")]
    [InlineData("order not accepted")]
    public async Task An_order_without_a_delivery_is_not_found(string what)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var agentId = await _factory.CreateSeenAgentAsync();
        var orderId = what == "unknown order" ? 999_999 : await _factory.PlaceOrderAsync();

        using var response = await SendAsync(admin, orderId, agentId);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "DeliveryNotFound");
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(agentId));
    }

    [Fact]
    public async Task An_unknown_agent_is_not_found_and_someone_who_is_no_agent_is_refused()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await AcceptedOrderAsync();

        await AssertRefusedAsync(admin, orderId, HttpStatusCode.NotFound, "UserNotFound", agentId: 999_999);
        await AssertRefusedAsync(
            admin, orderId, HttpStatusCode.Conflict, "DeliveryAgentNotInitializedException", _factory.NonAdminUserId);
    }

    // Accepted at 1, so the kitchen is slow from 31, with or without an agent on the way.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sending_an_agent_to_a_slow_order_puts_the_admins_name_on_it(bool someoneElseHasIt)
    {
        var (_, nadia) = await AdminAsync("Nadia Adel");
        var (omarId, omar) = await AdminAsync("Omar Samir");
        var orderId = await AcceptedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/handling", new { });
        }

        MoveClockTo(minute: 36);
        var agentId = await _factory.CreateSeenAgentAsync();
        await AssertSentAsync(omar, orderId, agentId);

        var row = await StuckRowAsync(nadia, orderId);
        Assert.NotNull(row);
        Assert.Equal(omarId, row.Value.GetProperty("handledById").GetInt32());
    }

    [Fact]
    public async Task Ready_food_without_an_agent_leaves_the_stuck_orders_after_a_send()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await AcceptedOrderAsync();
        MoveClockTo(minute: 4);
        await KitchenStartsPreparingAsync(orderId);
        MoveClockTo(minute: 5);
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
        MoveClockTo(minute: 12);
        Assert.NotNull(await StuckRowAsync(admin, orderId));

        await AssertSentAsync(admin, orderId, await _factory.CreateSeenAgentAsync());

        Assert.Null(await StuckRowAsync(admin, orderId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_delivery_someone_holds_is_not_taken_without_naming_them(bool nameSomeoneElse)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();
        var agentId = await _factory.CreateSeenAgentAsync();
        var someoneElse = await _factory.CreateSeenAgentAsync();

        await AssertRefusedAsync(
            admin, orderId, HttpStatusCode.Conflict, "DeliveryAlreadyAssignedException",
            agentId, nameSomeoneElse ? someoneElse : null);

        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(holderId));
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(agentId));
    }

    [Fact]
    public async Task A_delivery_the_named_holder_already_gave_back_is_simply_sent()
    {
        var (adminId, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();
        MoveClockTo(minute: 3);
        await _factory.ReleaseAsync(orderId, holderId);
        var agentId = await _factory.CreateSeenAgentAsync();

        MoveClockTo(minute: 4);
        var sent = await AssertSentAsync(admin, orderId, agentId, releaseAgentId: holderId);

        Assert.Equal(JsonValueKind.Null, sent.GetProperty("releasedAgentId").ValueKind);
        var entry = Assert.Single(
            await admin.ReadRecordAsync($"orderId={orderId}"), item => item.OccurredAt == At(4));
        Assert.Equal(("AgentSent", adminId, agentId), (entry.Action, entry.ActorId!.Value, entry.PersonId!.Value));
    }

    [Fact]
    public async Task Replacing_an_agent_frees_them_and_assigns_the_other_in_one_step()
    {
        var (adminId, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();
        var agentId = await _factory.CreateSeenAgentAsync("Dalia Magdy");
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);
        var before = await admin.ReadRecordAsync($"orderId={orderId}");

        MoveClockTo(minute: 5);
        var sent = await AssertSentAsync(admin, orderId, agentId, releaseAgentId: holderId);

        Assert.Equal(
            (agentId, holderId),
            (sent.GetProperty("agentId").GetInt32(), sent.GetProperty("releasedAgentId").GetInt32()));
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal("Dalia Magdy", order.GetProperty("agent").GetProperty("fullName").GetString());
        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(agentId));
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(holderId));
        // An Admin's action is not the agent being seen, so the freed agent can't be sent until their app asks.
        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Available, At(5), LastSeenAt: null, EndedAt: null),
            (await StoredPeriod.ReadAllAsync(_factory.Services, holderId))[^1]);
        // Newest first, so the Record tells it in the order it was done: released, then sent.
        var entries = await admin.ReadRecordAsync($"orderId={orderId}");
        Assert.Equal(before.Count + 2, entries.Count);
        Assert.Equal(
            [
                new RecordRow(At(5), "Admin", adminId, "AgentSent", orderId, deliveryId, 1, agentId),
                new RecordRow(At(5), "Admin", adminId, "DeliveryReleased", orderId, deliveryId, 1, holderId)
            ],
            entries.Take(2));
    }

    // Claimed at 2, so late from 17. The one who is sent at 20 gets the same 15 minutes.
    [Fact]
    public async Task Replacing_an_agent_who_has_not_arrived_takes_the_order_off_the_list_until_the_other_is_late_too()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();
        MoveClockTo(minute: 4);
        await KitchenStartsPreparingAsync(orderId);
        MoveClockTo(minute: 5);
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
        MoveClockTo(minute: 20);
        Assert.Equal("AgentNotArrived", (await StuckRowAsync(admin, orderId))?.GetProperty("problem").GetString());

        await AssertSentAsync(admin, orderId, await _factory.CreateSeenAgentAsync(), releaseAgentId: holderId);

        Assert.Null(await StuckRowAsync(admin, orderId));
        _factory.Clock.Set(At(35).AddTicks(-1));
        Assert.Null(await StuckRowAsync(admin, orderId));
        MoveClockTo(minute: 35);
        var late = await StuckRowAsync(admin, orderId);
        Assert.Equal("AgentNotArrived", late?.GetProperty("problem").GetString());
        Assert.Equal(At(20), late?.GetProperty("waitingSince").GetDateTime());
    }

    [Theory]
    [InlineData("not seen", "AgentNotSeenRecently")]
    [InlineData("offline", "AgentNotAvailableException")]
    [InlineData("busy", "AgentNotAvailableException")]
    [InlineData("suspended", "AgentNotAvailableException")]
    [InlineData("unknown", "UserNotFound")]
    public async Task A_replacement_who_cannot_take_it_leaves_the_first_agent_with_the_delivery(
        string why, string errorCode)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();
        var agentId = why switch
        {
            "not seen" => await _factory.CreateAvailableAgentAsync(),
            "busy" => (await ClaimedOrderAsync()).AgentId,
            "unknown" => 999_999,
            _ => await _factory.CreateSeenAgentAsync()
        };
        if (why == "offline")
        {
            await _factory.GoOfflineAsync(agentId);
        }
        else if (why == "suspended")
        {
            await admin.AssertOkAsync(
                $"/api/delivery-agent-applications/{agentId}/suspend", new { note = "Missed three pickups" });
        }

        await AssertRefusedAsync(
            admin,
            orderId,
            why == "unknown" ? HttpStatusCode.NotFound : HttpStatusCode.Conflict,
            errorCode,
            agentId,
            releaseAgentId: holderId);

        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(holderId));
    }

    [Fact]
    public async Task An_agent_cannot_replace_themselves()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();

        await AssertRefusedAsync(
            admin, orderId, HttpStatusCode.Conflict, "AgentNotAvailableException", holderId, releaseAgentId: holderId);

        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(holderId));
    }

    [Fact]
    public async Task An_agent_who_has_picked_the_order_up_is_not_replaced()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();
        MoveClockTo(minute: 3);
        await KitchenStartsPreparingAsync(orderId);
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
        await _factory.ArriveAsync(orderId, holderId);
        await _factory.PickUpAsync(orderId, holderId);
        var agentId = await _factory.CreateSeenAgentAsync();

        await AssertRefusedAsync(
            admin, orderId, HttpStatusCode.Conflict, "InvalidDeliveryStatusTransitionException",
            agentId, releaseAgentId: holderId);

        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(holderId));
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(agentId));
    }

    // The Admin's screen still shows the holder, who is Available again by now. "Not available" would be about neither.
    [Theory]
    [InlineData("cancelled")]
    [InlineData("delivered")]
    [InlineData("failed")]
    public async Task A_delivery_that_is_over_is_refused_as_over(string how)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, holderId) = await ClaimedOrderAsync();
        MoveClockTo(minute: 3);
        if (how == "cancelled")
        {
            await admin.AssertOkAsync($"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested" });
        }
        else
        {
            await KitchenStartsPreparingAsync(orderId);
            await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
            await _factory.ArriveAsync(orderId, holderId);
            await _factory.PickUpAsync(orderId, holderId);
            await _factory.GoOutForDeliveryAsync(orderId, holderId);
            await (how == "delivered"
                ? _factory.DeliverAsync(orderId, holderId)
                : _factory.FailAsync(orderId, holderId));
        }

        var agentId = await _factory.CreateSeenAgentAsync();

        await AssertRefusedAsync(
            admin, orderId, HttpStatusCode.Conflict, "DeliveryTerminalStateException",
            agentId, releaseAgentId: holderId);

        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(agentId));
    }

    // Accepted at 1, so the kitchen is slow from 31.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replacing_the_agent_of_a_slow_order_puts_the_admins_name_on_it(bool someoneElseHasIt)
    {
        var (_, nadia) = await AdminAsync("Nadia Adel");
        var (omarId, omar) = await AdminAsync("Omar Samir");
        var (orderId, holderId) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/handling", new { });
        }

        MoveClockTo(minute: 36);
        var agentId = await _factory.CreateSeenAgentAsync();
        await AssertSentAsync(omar, orderId, agentId, releaseAgentId: holderId);

        var row = await StuckRowAsync(nadia, orderId);
        Assert.NotNull(row);
        Assert.Equal(omarId, row.Value.GetProperty("handledById").GetInt32());
    }

    [Fact]
    public async Task Sending_an_agent_needs_admin_access()
    {
        var orderId = await AcceptedOrderAsync();
        var agentId = await _factory.CreateSeenAgentAsync();

        await _factory.AssertOnlyAdminsCanPostAsync($"/api/orders/{orderId}/send-agent", new { agentId });

        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(agentId));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"agentId":null}""")]
    [InlineData("""{"releaseAgentId":1}""")]
    [InlineData("""{"agentId":"Dalia"}""")]
    [InlineData("""{"agentId":""")]
    public async Task A_send_without_a_readable_agent_is_refused(string json)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await AcceptedOrderAsync();
        using var body = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await admin.PostAsync($"/api/orders/{orderId}/send-agent", body);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "ValidationFailed");
    }

    /// <summary>A send without an agent is always refused, so no client may read the contract as "optional".</summary>
    [Fact]
    public async Task The_contract_requires_the_agent_to_send()
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        var request = document.RootElement
            .GetProperty("components").GetProperty("schemas").GetProperty("SendAgentRequest");
        var body = document.RootElement
            .GetProperty("paths").GetProperty("/api/orders/{orderId}/send-agent")
            .GetProperty("post").GetProperty("requestBody");

        Assert.True(body.GetProperty("required").GetBoolean());
        Assert.Equal(["agentId"], request.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        var agentId = request.GetProperty("properties").GetProperty("agentId");
        Assert.False(agentId.TryGetProperty("nullable", out var nullable) && nullable.GetBoolean());
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private static Task<HttpResponseMessage> SendAsync(
        HttpClient admin, int orderId, int agentId, int? releaseAgentId = null) =>
        admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/send-agent",
            releaseAgentId is null ? (object)new { agentId } : new { agentId, releaseAgentId });

    private static async Task<JsonElement> AssertOkAsync(HttpResponseMessage response)
    {
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> AssertSentAsync(
        HttpClient admin, int orderId, int agentId, int? releaseAgentId = null)
    {
        using var response = await SendAsync(admin, orderId, agentId, releaseAgentId);
        return await AssertOkAsync(response);
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Answered {response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(errorCode, problem.RootElement.GetProperty("errorCode").GetString());
    }

    // A refused send changes neither the order's delivery nor its Record.
    private static async Task AssertRefusedAsync(
        HttpClient admin,
        int orderId,
        HttpStatusCode status,
        string errorCode,
        int agentId,
        int? releaseAgentId = null)
    {
        var delivery = (await admin.GetJsonAsync($"/api/orders/{orderId}")).GetProperty("delivery").GetRawText();
        var entries = await admin.ReadRecordAsync($"orderId={orderId}");

        using var response = await SendAsync(admin, orderId, agentId, releaseAgentId);

        await AssertProblemAsync(response, status, errorCode);
        Assert.Equal(
            delivery, (await admin.GetJsonAsync($"/api/orders/{orderId}")).GetProperty("delivery").GetRawText());
        Assert.Equal(entries, await admin.ReadRecordAsync($"orderId={orderId}"));
    }

    private async Task<(int Id, HttpClient Client)> AdminAsync(string fullName)
    {
        var id = await _factory.CreateAdminAsync(fullName);
        return (id, _factory.CreateClientFor(id));
    }

    // Placed at 0 by restaurant 1 and accepted at 1: a slow kitchen from 31.
    private async Task<int> AcceptedOrderAsync()
    {
        MoveClockTo(minute: 0);
        var orderId = await _factory.PlaceOrderAsync();
        MoveClockTo(minute: 1);
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        return orderId;
    }

    // Then claimed at 2 by an agent whose app is open.
    private async Task<(int OrderId, int AgentId)> ClaimedOrderAsync()
    {
        var orderId = await AcceptedOrderAsync();
        var agentId = await _factory.CreateSeenAgentAsync();
        MoveClockTo(minute: 2);
        await _factory.ClaimAsync(orderId, agentId);
        return (orderId, agentId);
    }

    private Task KitchenStartsPreparingAsync(int orderId) =>
        _factory.RunAsync<StartPreparingHandler, PreparingOrder>(
            handler => handler.Handle(new StartPreparingCommand(orderId, new FulfillmentActor.Restaurant(1))));

    private static async Task<JsonElement?> StuckRowAsync(HttpClient admin, int orderId)
    {
        for (var page = 1; ; page++)
        {
            var items = (await admin.GetJsonAsync($"/api/orders/stuck?page={page}&pageSize=50"))
                .GetProperty("items").EnumerateArray().ToList();
            if (items.Count == 0)
            {
                return null;
            }

            foreach (var row in items.Where(row => row.GetProperty("id").GetInt32() == orderId))
            {
                return row;
            }
        }
    }
}
