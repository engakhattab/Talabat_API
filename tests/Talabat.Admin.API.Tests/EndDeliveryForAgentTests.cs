using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Users;
using Talabat.Tests.Shared;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T5b, spec 014 "Acting for others": after pickup an Admin ends the delivery for an agent who can't, over
/// <c>POST /api/orders/{id}/fail-delivery</c> and <c>/deliver</c>. This revises BR-DEL-018, where only the
/// assigned agent could fail one.
/// </summary>
public sealed class EndDeliveryForAgentTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public EndDeliveryForAgentTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Theory]
    [InlineData(DeliveryStatus.PickedUp)]
    [InlineData(DeliveryStatus.OutForDelivery)]
    public async Task Failing_a_delivery_for_an_agent_ends_it_frees_them_and_is_recorded(DeliveryStatus from)
    {
        var (adminId, admin) = await AdminAsync("Nadia Adel");
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync(from, "Hassan Ali");
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);

        MoveClockTo(minute: 8);
        using var response = await admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/fail-delivery",
            new { reasonCode = "CustomerUnreachable", note = "  Phone died; nobody answered the door  " });

        var failed = await AssertOkAsync(response);
        Assert.Equal(
            ["agentId", "deliveryId", "deliveryStatus", "failedAt", "orderId", "reasonCode"],
            failed.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            (orderId, deliveryId, agentId, "Failed", "CustomerUnreachable", At(8)),
            (
                failed.GetProperty("orderId").GetInt32(),
                failed.GetProperty("deliveryId").GetInt32(),
                failed.GetProperty("agentId").GetInt32(),
                failed.GetProperty("deliveryStatus").GetString()!,
                failed.GetProperty("reasonCode").GetString()!,
                failed.GetProperty("failedAt").GetDateTime()));
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal(
            ("DeliveryFailed", "CustomerUnreachable", "Phone died; nobody answered the door", At(8), "Hassan Ali"),
            (
                order.GetProperty("status").GetString()!,
                order.GetProperty("reasonCode").GetString()!,
                order.GetProperty("reasonNote").GetString()!,
                order.GetProperty("delivery").GetProperty("failedAt").GetDateTime(),
                order.GetProperty("agent").GetProperty("fullName").GetString()!));
        Assert.Equal("DeliveryFailed", await _factory.CustomerStatusAsync(_factory.NonAdminUserId, orderId));
        await AssertFreedAsync(agentId, At(8));
        Assert.Equal(
            new RecordRow(
                At(8), "Admin", adminId, "DeliveryFailed", orderId, deliveryId, 1, agentId,
                "CustomerUnreachable", "Phone died; nobody answered the door"),
            Assert.Single(await admin.ReadRecordAsync($"orderId={orderId}"), entry => entry.Actor == "Admin"));
    }

    // When the agent never said they set out, no time is made up for it.
    [Theory]
    [InlineData(DeliveryStatus.PickedUp)]
    [InlineData(DeliveryStatus.OutForDelivery)]
    public async Task Delivering_for_an_agent_ends_the_delivery_frees_them_and_is_recorded(DeliveryStatus from)
    {
        var (adminId, admin) = await AdminAsync("Nadia Adel");
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync(from, "Hassan Ali");
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);

        MoveClockTo(minute: 8);
        using var response = await admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/deliver", new { note = "  The customer has the food  " });

        var delivered = await AssertOkAsync(response);
        Assert.Equal(
            ["agentId", "deliveredAt", "deliveryId", "deliveryStatus", "orderId"],
            delivered.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            (orderId, deliveryId, agentId, "Delivered", At(8)),
            (
                delivered.GetProperty("orderId").GetInt32(),
                delivered.GetProperty("deliveryId").GetInt32(),
                delivered.GetProperty("agentId").GetInt32(),
                delivered.GetProperty("deliveryStatus").GetString()!,
                delivered.GetProperty("deliveredAt").GetDateTime()));
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal(
            ("Delivered", At(8), "Hassan Ali"),
            (
                order.GetProperty("status").GetString()!,
                order.GetProperty("delivery").GetProperty("deliveredAt").GetDateTime(),
                order.GetProperty("agent").GetProperty("fullName").GetString()!));
        Assert.Equal(
            from == DeliveryStatus.PickedUp ? JsonValueKind.Null : JsonValueKind.String,
            order.GetProperty("delivery").GetProperty("outForDeliveryAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, order.GetProperty("reasonNote").ValueKind);
        Assert.Equal("Delivered", await _factory.CustomerStatusAsync(_factory.NonAdminUserId, orderId));
        await AssertFreedAsync(agentId, At(8));
        Assert.Equal(
            new RecordRow(
                At(8), "Admin", adminId, "OrderDelivered", orderId, deliveryId, 1, agentId,
                Note: "The customer has the food"),
            Assert.Single(await admin.ReadRecordAsync($"orderId={orderId}"), entry => entry.Actor == "Admin"));
    }

    // Picked up at 0, so a drop-off is late from 45. Delivered, the order has no problem left.
    [Fact]
    public async Task A_late_drop_off_marked_delivered_leaves_the_stuck_orders()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, _) = await _factory.OrderOnTheWayAsync();
        MoveClockTo(minute: 50);
        Assert.NotNull(await admin.StuckRowAsync(orderId));

        await admin.AssertOkAsync($"/api/orders/{orderId}/deliver", Accepted("deliver"));

        Assert.Null(await admin.StuckRowAsync(orderId));
    }

    [Theory]
    [InlineData("fail-delivery", DeliveryStatus.Assigned)]
    [InlineData("deliver", DeliveryStatus.Assigned)]
    [InlineData("fail-delivery", DeliveryStatus.ArrivedAtRestaurant)]
    [InlineData("deliver", DeliveryStatus.ArrivedAtRestaurant)]
    public async Task An_admin_ends_only_a_delivery_that_was_picked_up(string action, DeliveryStatus stage)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync(stage);

        await AssertRefusedAsync(
            admin, orderId, action, Body(action), HttpStatusCode.Conflict, "InvalidDeliveryStatusTransitionException");

        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(agentId));
    }

    [Theory]
    [InlineData("fail-delivery")]
    [InlineData("deliver")]
    public async Task A_delivery_nobody_has_claimed_is_not_ended(string action)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");

        await AssertRefusedAsync(
            admin, orderId, action, Body(action), HttpStatusCode.Conflict, "DeliveryNotAssignedException");
    }

    [Theory]
    [InlineData("fail-delivery", "unknown order")]
    [InlineData("deliver", "unknown order")]
    [InlineData("fail-delivery", "order not accepted")]
    [InlineData("deliver", "order not accepted")]
    public async Task An_order_without_a_delivery_is_not_found(string action, string what)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = what == "unknown order" ? 999_999 : await _factory.PlaceOrderAsync();

        using var response = await admin.PostAsJsonAsync($"/api/orders/{orderId}/{action}", Accepted(action));

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "DeliveryNotFound");
        Assert.Empty(await admin.ReadRecordAsync($"orderId={orderId}"));
    }

    // The Admin's screen still shows the delivery as on the way. Cancelled before a claim, it never had an agent.
    [Theory]
    [InlineData("fail-delivery", "delivered")]
    [InlineData("deliver", "delivered")]
    [InlineData("fail-delivery", "failed")]
    [InlineData("deliver", "failed")]
    [InlineData("fail-delivery", "cancelled")]
    [InlineData("deliver", "cancelled")]
    [InlineData("fail-delivery", "cancelled unclaimed")]
    [InlineData("deliver", "cancelled unclaimed")]
    public async Task A_delivery_that_is_over_is_refused_as_over(string action, string how)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        int orderId;
        if (how == "cancelled unclaimed")
        {
            orderId = await _factory.PlaceOrderAsync();
            await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        }
        else
        {
            (orderId, var agentId) = await _factory.OrderOnTheWayAsync(
                how == "cancelled" ? DeliveryStatus.Assigned : DeliveryStatus.OutForDelivery);
            if (how == "delivered")
            {
                await _factory.DeliverAsync(orderId, agentId);
            }
            else if (how == "failed")
            {
                await _factory.FailAsync(orderId, agentId);
            }
        }

        if (how.StartsWith("cancelled", StringComparison.Ordinal))
        {
            await admin.AssertOkAsync($"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested" });
        }

        await AssertRefusedAsync(
            admin, orderId, action, Body(action), HttpStatusCode.Conflict, "DeliveryTerminalStateException");
    }

    [Theory]
    [InlineData("fail-delivery")]
    [InlineData("deliver")]
    public async Task An_agent_who_carries_another_order_by_now_keeps_it(string action)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync(DeliveryStatus.OutForDelivery);
        await _factory.DeliverAsync(orderId, agentId);
        var otherOrderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{otherOrderId}/accept");
        await _factory.ClaimAsync(otherOrderId, agentId);
        var other = await DeliveryTextAsync(admin, otherOrderId);

        await AssertRefusedAsync(
            admin, orderId, action, Body(action), HttpStatusCode.Conflict, "DeliveryTerminalStateException");

        Assert.Equal(other, await DeliveryTextAsync(admin, otherOrderId));
        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(agentId));
    }

    // Refused before anything is looked up, so the unknown order is told the same.
    [Theory]
    [InlineData("fail-delivery", """{"reasonCode":"WrongAddress"}""")]
    [InlineData("fail-delivery", """{"reasonCode":"WrongAddress","note":null}""")]
    [InlineData("fail-delivery", """{"reasonCode":"WrongAddress","note":"   "}""")]
    [InlineData("deliver", "{}")]
    [InlineData("deliver", """{"note":null}""")]
    [InlineData("deliver", """{"note":"   "}""")]
    public async Task Ending_a_delivery_needs_a_note(string action, string json)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync();

        await AssertRefusedAsync(admin, orderId, action, json, HttpStatusCode.BadRequest, "NoteRequired");
        using var content = Json(json);
        using var unknown = await admin.PostAsync($"/api/orders/999999/{action}", content);

        await AssertProblemAsync(unknown, HttpStatusCode.BadRequest, "NoteRequired");
        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(agentId));
    }

    [Theory]
    [InlineData("fail-delivery")]
    [InlineData("deliver")]
    public async Task A_note_of_500_characters_fits_and_501_does_not(string action)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, _) = await _factory.OrderOnTheWayAsync();

        await AssertRefusedAsync(
            admin, orderId, action, Body(action, new string('a', 501)),
            HttpStatusCode.BadRequest, "ReasonNoteTooLongException");
        using var content = Json(Body(action, new string('a', 500)));
        using var fits = await admin.PostAsync($"/api/orders/{orderId}/{action}", content);

        await AssertOkAsync(fits);
    }

    [Theory]
    [InlineData("""{"note":"Phone died"}""", "ValidationFailed")]
    [InlineData("""{"note":"Phone died","reasonCode":null}""", "ValidationFailed")]
    [InlineData("""{"note":"Phone died","reasonCode":"FlatTyre"}""", "ValidationFailed")]
    [InlineData("""{"note":""", "ValidationFailed")]
    [InlineData("""{"note":"Phone died","reasonCode":"KitchenIssue"}""", "ReasonCodeNotAllowedException")]
    public async Task A_failure_needs_a_readable_code_of_a_failure(string json, string errorCode)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync();

        await AssertRefusedAsync(admin, orderId, "fail-delivery", json, HttpStatusCode.BadRequest, errorCode);

        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(agentId));
    }

    // Picked up at 0, so a drop-off is late from 45. The failure an Admin reports after that keeps their name on it.
    [Fact]
    public async Task A_late_drop_off_an_admin_fails_stays_listed_with_their_name()
    {
        var (omarId, omar) = await AdminAsync("Omar Samir");
        var (orderId, _) = await _factory.OrderOnTheWayAsync();
        MoveClockTo(minute: 50);

        await omar.AssertOkAsync($"/api/orders/{orderId}/fail-delivery", new { reasonCode = "Other", note = "Crash" });

        var row = await omar.StuckRowAsync(orderId);
        Assert.NotNull(row);
        Assert.Equal(
            ("DeliveryFailed", (int?)omarId),
            (row.Value.GetProperty("problem").GetString()!, Number(row.Value, "handledById")));
    }

    // It was not stuck when the Admin failed it: that step made it so, and puts no name on it.
    [Fact]
    public async Task A_drop_off_an_admin_fails_in_time_is_listed_without_a_name()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, _) = await _factory.OrderOnTheWayAsync();
        MoveClockTo(minute: 20);

        await admin.AssertOkAsync($"/api/orders/{orderId}/fail-delivery", Accepted("fail-delivery"));

        var row = await admin.StuckRowAsync(orderId);
        Assert.NotNull(row);
        Assert.Null(Number(row.Value, "handledById"));
    }

    [Theory]
    [InlineData("fail-delivery")]
    [InlineData("deliver")]
    public async Task Ending_a_delivery_needs_admin_access(string action)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync();
        var delivery = await DeliveryTextAsync(admin, orderId);

        await _factory.AssertOnlyAdminsCanPostAsync($"/api/orders/{orderId}/{action}", Accepted(action));

        Assert.Equal(delivery, await DeliveryTextAsync(admin, orderId));
        Assert.Equal(DeliveryAgentStatus.Busy, await _factory.AgentStatusAsync(agentId));
    }

    /// <summary>A failure without these is always refused, so no client may read the contract as "optional".</summary>
    [Fact]
    public async Task The_contract_requires_the_reason_code_and_the_note_of_a_failure() =>
        await AssertContractRequiresAsync("fail-delivery", "FailDeliveryRequest", "note", "reasonCode");

    [Fact]
    public async Task The_contract_requires_the_note_of_a_delivery_marked_delivered() =>
        await AssertContractRequiresAsync("deliver", "DeliverOrderRequest", "note");

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    // A body the route accepts.
    private static string Body(string action, string note = "Phone died") =>
        JsonSerializer.Serialize(
            action == "fail-delivery"
                ? (object)new { reasonCode = "CustomerUnreachable", note }
                : new { note });

    // The same, to be posted as an object.
    private static JsonElement Accepted(string action) => JsonSerializer.Deserialize<JsonElement>(Body(action));

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static int? Number(JsonElement row, string name) =>
        row.GetProperty(name) is { ValueKind: JsonValueKind.Number } value ? value.GetInt32() : null;

    private static async Task<JsonElement> AssertOkAsync(HttpResponseMessage response)
    {
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Answered {response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(errorCode, problem.RootElement.GetProperty("errorCode").GetString());
    }

    // The order has no delivery of its own to compare when it has none.
    private static async Task<string> DeliveryTextAsync(HttpClient admin, int orderId) =>
        (await admin.GetJsonAsync($"/api/orders/{orderId}")).GetProperty("delivery").GetRawText();

    // A refused step changes neither the order's delivery nor its Record.
    private static async Task AssertRefusedAsync(
        HttpClient admin,
        int orderId,
        string action,
        string json,
        HttpStatusCode status,
        string errorCode)
    {
        var delivery = await DeliveryTextAsync(admin, orderId);
        var entries = await admin.ReadRecordAsync($"orderId={orderId}");

        using var content = Json(json);
        using var response = await admin.PostAsync($"/api/orders/{orderId}/{action}", content);

        await AssertProblemAsync(response, status, errorCode);
        Assert.Equal(delivery, await DeliveryTextAsync(admin, orderId));
        Assert.Equal(entries, await admin.ReadRecordAsync($"orderId={orderId}"));
    }

    // Available again, and not counted until their app asks: an Admin's action is not the agent being seen.
    private async Task AssertFreedAsync(int agentId, DateTime at)
    {
        Assert.Equal(DeliveryAgentStatus.Available, await _factory.AgentStatusAsync(agentId));
        Assert.Equal(
            new StoredPeriod(DeliveryAgentStatus.Available, at, LastSeenAt: null, EndedAt: null),
            (await StoredPeriod.ReadAllAsync(_factory.Services, agentId))[^1]);
    }

    private async Task AssertContractRequiresAsync(string action, string schema, params string[] properties)
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        var body = document.RootElement
            .GetProperty("paths").GetProperty($"/api/orders/{{orderId}}/{action}")
            .GetProperty("post").GetProperty("requestBody");
        var request = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schema);

        Assert.True(body.GetProperty("required").GetBoolean());
        Assert.Equal(
            properties,
            request.GetProperty("required").EnumerateArray().Select(name => name.GetString()!)
                .Order(StringComparer.Ordinal));
        foreach (var property in properties)
        {
            var value = request.GetProperty("properties").GetProperty(property);
            Assert.False(
                value.TryGetProperty("nullable", out var nullable) && nullable.GetBoolean(),
                $"{property} may be null in the contract.");
        }
    }

    private async Task<(int Id, HttpClient Client)> AdminAsync(string fullName)
    {
        var id = await _factory.CreateAdminAsync(fullName);
        return (id, _factory.CreateClientFor(id));
    }
}
