using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.DeliveryManagement;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T5b, spec 014 "Acting for others": an Admin records how a delivery failure was settled, over
/// <c>POST /api/orders/{id}/resolution</c>. The delivery stays Failed and leaves the Stuck Orders.
/// </summary>
public sealed class ResolutionTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public ResolutionTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Theory]
    [InlineData("CustomerReordered", null, false)]
    [InlineData("CustomerReordered", "Ordered again at 19:20", true)]
    [InlineData("CustomerNoLongerWantsIt", null, true)]
    [InlineData("CustomerNoLongerWantsIt", "Said so on the phone", false)]
    [InlineData("CustomerNotReached", null, false)]
    [InlineData("CustomerNotReached", "Three calls", true)]
    [InlineData("Other", "Paid back in cash", false)]
    public async Task A_resolution_settles_a_failure_and_the_delivery_stays_failed(
        string outcome, string? note, bool failedByAnAdmin)
    {
        var (adminId, admin) = await AdminAsync("Nadia Adel");
        var orderId = await FailedOrderAsync(failedByAnAdmin);
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);
        var before = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal(JsonValueKind.Null, before.GetProperty("resolution").ValueKind);
        Assert.NotNull(await admin.StuckRowAsync(orderId));

        MoveClockTo(minute: 30);
        using var response = await admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/resolution", new { outcome, note = note is null ? null : $"  {note}  " });

        var recorded = await AssertOkAsync(response);
        Assert.Equal(
            ["deliveryId", "note", "orderId", "outcome", "resolvedAt"],
            recorded.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            (orderId, deliveryId, outcome, note, At(30)),
            (
                recorded.GetProperty("orderId").GetInt32(),
                recorded.GetProperty("deliveryId").GetInt32(),
                recorded.GetProperty("outcome").GetString()!,
                recorded.GetProperty("note").GetString(),
                recorded.GetProperty("resolvedAt").GetDateTime()));
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        var resolution = order.GetProperty("resolution");
        Assert.Equal(
            (outcome, note, At(30)),
            (
                resolution.GetProperty("outcome").GetString()!,
                resolution.GetProperty("note").GetString(),
                resolution.GetProperty("resolvedAt").GetDateTime()));
        Assert.Equal(
            before.GetProperty("delivery").GetRawText(), order.GetProperty("delivery").GetRawText());
        Assert.Equal("DeliveryFailed", await _factory.CustomerStatusAsync(_factory.NonAdminUserId, orderId));
        Assert.Null(await admin.StuckRowAsync(orderId));
        Assert.DoesNotContain(orderId, await IdsAsync(admin, "stuck=true"));
        Assert.Contains(orderId, await IdsAsync(admin, "stuck=false"));
        Assert.Equal(
            new RecordRow(At(30), "Admin", adminId, "ResolutionRecorded", orderId, deliveryId, 1, null, Note: note),
            Assert.Single(
                await admin.ReadRecordAsync($"orderId={orderId}"), entry => entry.Action == "ResolutionRecorded"));
        using var handling = await admin.PostAsJsonAsync($"/api/orders/{orderId}/handling", new { });
        await AssertProblemAsync(handling, HttpStatusCode.Conflict, "OrderNotStuck");
    }

    [Theory]
    [InlineData("""{"outcome":"Other"}""", "NoteRequired")]
    [InlineData("""{"outcome":"Other","note":"   "}""", "NoteRequired")]
    [InlineData("{}", "ValidationFailed")]
    [InlineData("""{"note":"Why"}""", "ValidationFailed")]
    [InlineData("""{"outcome":null}""", "ValidationFailed")]
    [InlineData("""{"outcome":"Refunded"}""", "ValidationFailed")]
    [InlineData("""{"outcome":""", "ValidationFailed")]
    [InlineData("""{"outcome":99}""", "ArgumentOutOfRangeException")]
    public async Task A_resolution_that_cannot_be_read_is_refused(string json, string errorCode)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await FailedOrderAsync();

        await AssertRefusedAsync(admin, orderId, json, HttpStatusCode.BadRequest, errorCode);

        Assert.NotNull(await admin.StuckRowAsync(orderId));
    }

    [Fact]
    public async Task A_note_of_501_characters_is_refused()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await FailedOrderAsync();

        await AssertRefusedAsync(
            admin, orderId, JsonSerializer.Serialize(new { outcome = "Other", note = new string('a', 501) }),
            HttpStatusCode.BadRequest, "ReasonNoteTooLongException");
    }

    [Theory]
    [InlineData("waiting")]
    [InlineData("on the way")]
    [InlineData("delivered")]
    [InlineData("cancelled")]
    public async Task A_delivery_that_did_not_fail_is_not_resolved(string what)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        int orderId;
        if (what is "waiting" or "cancelled")
        {
            orderId = await _factory.PlaceOrderAsync();
            await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
            if (what == "cancelled")
            {
                await admin.AssertOkAsync($"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested" });
            }
        }
        else
        {
            (orderId, var agentId) = await _factory.OrderOnTheWayAsync(DeliveryStatus.OutForDelivery);
            if (what == "delivered")
            {
                await _factory.DeliverAsync(orderId, agentId);
            }
        }

        await AssertRefusedAsync(
            admin, orderId, """{"outcome":"CustomerReordered"}""", HttpStatusCode.Conflict, "DeliveryNotFailed");
    }

    [Theory]
    [InlineData("unknown order")]
    [InlineData("order not accepted")]
    public async Task An_order_without_a_delivery_is_not_found(string what)
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = what == "unknown order" ? 999_999 : await _factory.PlaceOrderAsync();

        using var response = await admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/resolution", new { outcome = "CustomerReordered" });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "DeliveryNotFound");
        Assert.Empty(await admin.ReadRecordAsync($"orderId={orderId}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_resolution_is_refused_and_the_first_is_unchanged(bool anotherAdmin)
    {
        var (_, nadia) = await AdminAsync("Nadia Adel");
        var (_, omar) = await AdminAsync("Omar Samir");
        var orderId = await FailedOrderAsync();
        await nadia.AssertOkAsync(
            $"/api/orders/{orderId}/resolution", new { outcome = "CustomerReordered", note = "Order 12" });
        MoveClockTo(minute: 40);

        await AssertRefusedAsync(
            anotherAdmin ? omar : nadia, orderId, """{"outcome":"CustomerNotReached"}""",
            HttpStatusCode.Conflict, "DeliveryAlreadyResolved");

        var resolution = (await nadia.GetJsonAsync($"/api/orders/{orderId}")).GetProperty("resolution");
        Assert.Equal("CustomerReordered", resolution.GetProperty("outcome").GetString());
        Assert.Single(
            await nadia.ReadRecordAsync($"orderId={orderId}"), entry => entry.Action == "ResolutionRecorded");
    }

    [Fact]
    public async Task Recording_a_resolution_needs_admin_access()
    {
        var (_, admin) = await AdminAsync("Nadia Adel");
        var orderId = await FailedOrderAsync();

        await _factory.AssertOnlyAdminsCanPostAsync(
            $"/api/orders/{orderId}/resolution", new { outcome = "CustomerReordered" });

        Assert.Equal(
            JsonValueKind.Null,
            (await admin.GetJsonAsync($"/api/orders/{orderId}")).GetProperty("resolution").ValueKind);
    }

    /// <summary>Only the outcome must be sent; a note is needed for Other alone.</summary>
    [Fact]
    public async Task The_contract_requires_the_outcome_only()
    {
        using var client = _factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        var body = document.RootElement
            .GetProperty("paths").GetProperty("/api/orders/{orderId}/resolution")
            .GetProperty("post").GetProperty("requestBody");
        var request = document.RootElement
            .GetProperty("components").GetProperty("schemas").GetProperty("RecordResolutionRequest");

        Assert.True(body.GetProperty("required").GetBoolean());
        Assert.Equal(["outcome"], request.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.True(request.GetProperty("properties").GetProperty("note").GetProperty("nullable").GetBoolean());
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    // Picked up at 0 and failed at 10, by the agent or by another Admin on their behalf.
    private async Task<int> FailedOrderAsync(bool byAnAdmin = false)
    {
        MoveClockTo(minute: 0);
        var (orderId, agentId) = await _factory.OrderOnTheWayAsync();
        MoveClockTo(minute: 10);
        if (byAnAdmin)
        {
            using var admin = _factory.CreateClientFor(_factory.AdminUserId);
            await admin.AssertOkAsync(
                $"/api/orders/{orderId}/fail-delivery",
                new { reasonCode = "CustomerUnreachable", note = "Phone died" });
        }
        else
        {
            await _factory.FailAsync(orderId, agentId);
        }

        MoveClockTo(minute: 20);
        return orderId;
    }

    // Every page of the orders' list under this filter.
    private static async Task<IReadOnlyList<int>> IdsAsync(HttpClient admin, string filter)
    {
        var ids = new List<int>();
        for (var page = 1; ; page++)
        {
            var items = (await admin.GetJsonAsync($"/api/orders?{filter}&page={page}&pageSize=50"))
                .GetProperty("items").EnumerateArray().ToList();
            if (items.Count == 0)
            {
                return ids;
            }

            ids.AddRange(items.Select(item => item.GetProperty("id").GetInt32()));
        }
    }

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

    // A refused Resolution changes neither the order nor its Record.
    private static async Task AssertRefusedAsync(
        HttpClient admin, int orderId, string json, HttpStatusCode status, string errorCode)
    {
        var order = (await admin.GetJsonAsync($"/api/orders/{orderId}")).GetRawText();
        var entries = await admin.ReadRecordAsync($"orderId={orderId}");

        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await admin.PostAsync($"/api/orders/{orderId}/resolution", content);

        await AssertProblemAsync(response, status, errorCode);
        Assert.Equal(order, (await admin.GetJsonAsync($"/api/orders/{orderId}")).GetRawText());
        Assert.Equal(entries, await admin.ReadRecordAsync($"orderId={orderId}"));
    }

    private async Task<(int Id, HttpClient Client)> AdminAsync(string fullName)
    {
        var id = await _factory.CreateAdminAsync(fullName);
        return (id, _factory.CreateClientFor(id));
    }
}
