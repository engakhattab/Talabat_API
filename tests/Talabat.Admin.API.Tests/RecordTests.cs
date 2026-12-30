using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T2, spec 014 "The Record", ADR-0003: every Admin action is kept, with who did it, to what, and why. The entries
/// are read back over <c>GET /api/record</c>.
/// </summary>
public sealed class RecordTests : IClassFixture<AdminWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public RecordTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Fact]
    public async Task Accepting_an_order_leaves_one_entry_with_the_admin_who_did_it()
    {
        var adminId = await _factory.CreateAdminAsync();
        using var admin = _factory.CreateClientFor(adminId);
        var orderId = await _factory.PlaceOrderAsync();

        MoveClockTo(minute: 3);
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");

        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);
        Assert.Equal(
            [new RecordRow(At(3), "Admin", adminId, "OrderAccepted", orderId, deliveryId, 1, null)],
            await EntriesOfOrderAsync(admin, orderId));
    }

    [Fact]
    public async Task A_refused_accept_leaves_no_entry()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");

        using var again = await admin.PostAsync($"/api/orders/{orderId}/accept", null);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Single(await EntriesOfOrderAsync(admin, orderId));
    }

    [Fact]
    public async Task Two_admins_accepting_one_order_leave_one_entry()
    {
        var secondAdminId = await _factory.CreateAdminAsync();
        using var first = _factory.CreateClientFor(_factory.AdminUserId);
        using var second = _factory.CreateClientFor(secondAdminId);
        var orderId = await _factory.PlaceOrderAsync();

        var hold = _factory.SaveGate.HoldNextSaveBeforeWriting();
        var held = first.PostAsync($"/api/orders/{orderId}/accept", null);
        await hold.Reached;
        await second.AssertOkAsync($"/api/orders/{orderId}/accept");
        hold.Release();

        using var lost = await held;
        Assert.Equal(HttpStatusCode.Conflict, lost.StatusCode);
        var entry = Assert.Single(await EntriesOfOrderAsync(second, orderId));
        Assert.Equal(secondAdminId, entry.ActorId);
    }

    [Fact]
    public async Task Rejecting_an_order_leaves_one_entry_with_the_reason_and_the_note()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();

        MoveClockTo(minute: 4);
        await admin.AssertOkAsync(
            $"/api/orders/{orderId}/reject", new { reasonCode = "ItemsUnavailable", note = "No more koshari" });

        Assert.Equal(
            [new RecordRow(
                At(4), "Admin", _factory.AdminUserId, "OrderRejected", orderId, null, 1, null,
                "ItemsUnavailable", "No more koshari")],
            await EntriesOfOrderAsync(admin, orderId));
    }

    [Fact]
    public async Task A_reject_without_the_note_its_reason_needs_leaves_no_entry()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();

        using var refused = await admin.PostAsJsonAsync($"/api/orders/{orderId}/reject", new { reasonCode = "Other" });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty(await EntriesOfOrderAsync(admin, orderId));
    }

    [Fact]
    public async Task Each_kitchen_step_an_admin_takes_leaves_one_entry()
    {
        var adminId = await _factory.CreateAdminAsync();
        using var admin = _factory.CreateClientFor(adminId);
        var orderId = await AcceptOrderAtAsync(admin, minute: 1);
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);

        MoveClockTo(minute: 2);
        await admin.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
        MoveClockTo(minute: 6);
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");

        Assert.Equal(
            [
                new RecordRow(At(6), "Admin", adminId, "OrderMarkedReady", orderId, null, 1, null),
                new RecordRow(At(2), "Admin", adminId, "PreparationStarted", orderId, null, 1, null),
                new RecordRow(At(1), "Admin", adminId, "OrderAccepted", orderId, deliveryId, 1, null)
            ],
            await EntriesOfOrderAsync(admin, orderId));
    }

    [Fact]
    public async Task Cancelling_an_order_leaves_one_entry_naming_the_agent_it_was_taken_from()
    {
        var adminId = await _factory.CreateAdminAsync();
        using var admin = _factory.CreateClientFor(adminId);
        var orderId = await AcceptOrderAtAsync(admin, minute: 1);
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);
        var agentId = await _factory.CreateAvailableAgentAsync();
        await _factory.ClaimWithoutRecordingAsync(orderId, agentId);

        MoveClockTo(minute: 8);
        await admin.AssertOkAsync(
            $"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested", note = "  Called support  " });

        Assert.Equal(
            new RecordRow(
                At(8), "Admin", adminId, "OrderCancelled", orderId, deliveryId, 1, agentId,
                "CustomerRequested", "Called support"),
            Assert.Single(await EntriesOfOrderAsync(admin, orderId), entry => entry.Action == "OrderCancelled"));
    }

    [Fact]
    public async Task Cancelling_an_order_without_a_delivery_names_no_delivery_and_no_agent()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();

        MoveClockTo(minute: 2);
        await admin.AssertOkAsync($"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested" });

        Assert.Equal(
            [new RecordRow(
                At(2), "Admin", _factory.AdminUserId, "OrderCancelled", orderId, null, 1, null, "CustomerRequested")],
            await EntriesOfOrderAsync(admin, orderId));
    }

    [Fact]
    public async Task Releasing_an_agents_delivery_leaves_one_entry_naming_the_agent()
    {
        var adminId = await _factory.CreateAdminAsync();
        using var admin = _factory.CreateClientFor(adminId);
        var orderId = await AcceptOrderAtAsync(admin, minute: 1);
        var deliveryId = await _factory.DeliveryIdOfAsync(orderId);
        var agentId = await _factory.CreateAvailableAgentAsync();
        await _factory.ClaimWithoutRecordingAsync(orderId, agentId);

        MoveClockTo(minute: 12);
        await admin.AssertOkAsync($"/api/orders/{orderId}/release-agent");

        Assert.Equal(
            new RecordRow(At(12), "Admin", adminId, "DeliveryReleased", orderId, deliveryId, 1, agentId),
            Assert.Single(await EntriesOfOrderAsync(admin, orderId), entry => entry.Action == "DeliveryReleased"));
    }

    // ---- The list ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_record_lists_newest_first_and_the_later_of_two_at_one_time_first()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var later = await AcceptOrderAtAsync(admin, minute: 9);
        var tiedFirst = await AcceptOrderAtAsync(admin, minute: 5);
        var tiedSecond = await AcceptOrderAtAsync(admin, minute: 5);

        var listed = (await admin.ReadRecordAsync())
            .Select(entry => entry.OrderId!.Value)
            .Where(orderId => orderId == later || orderId == tiedFirst || orderId == tiedSecond);

        Assert.Equal([later, tiedSecond, tiedFirst], listed);
    }

    [Fact]
    public async Task The_record_is_paged_with_the_real_total_and_a_clamped_page()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        await AcceptOrderAtAsync(admin, minute: 1);
        await AcceptOrderAtAsync(admin, minute: 2);
        var total = (await admin.ReadRecordAsync()).Count;

        var second = await admin.GetFromJsonAsync<JsonElement>("/api/record?page=2&pageSize=1");
        var clamped = await admin.GetFromJsonAsync<JsonElement>("/api/record?page=0&pageSize=500");

        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(1, second.GetProperty("pageSize").GetInt32());
        Assert.Equal(total, second.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, second.GetProperty("items").GetArrayLength());
        Assert.Equal(1, clamped.GetProperty("page").GetInt32());
        Assert.Equal(50, clamped.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task Reading_the_record_needs_admin_access()
    {
        using var anonymous = _factory.CreateClient();
        using var wrongScope = _factory.CreateClientFor(_factory.AdminUserId, "Admin", "delivery.api");
        using var wrongRole = _factory.CreateClientFor(_factory.AdminUserId, "Customer");
        using var revoked = _factory.CreateClientFor(_factory.NonAdminUserId, "Admin");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/record")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongScope.GetAsync("/api/record")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongRole.GetAsync("/api/record")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await revoked.GetAsync("/api/record")).StatusCode);
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private static async Task<IReadOnlyList<RecordRow>> EntriesOfOrderAsync(HttpClient admin, int orderId) =>
        (await admin.ReadRecordAsync()).Where(entry => entry.OrderId == orderId).ToList();

    private async Task<int> AcceptOrderAtAsync(HttpClient admin, int minute)
    {
        MoveClockTo(minute);
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        return orderId;
    }
}
