using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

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

    // ---- Delivery Agent applications and agents ------------------------------------------------------------------

    [Fact]
    public async Task Approving_suspending_and_reactivating_an_agent_each_leave_one_entry()
    {
        var adminId = await _factory.CreateAdminAsync();
        using var admin = _factory.CreateClientFor(adminId);
        var agentId = await _factory.CreateApplicantAsync();

        MoveClockTo(minute: 1);
        await admin.AssertOkAsync(ApplicationUrl(agentId, "approve"));
        MoveClockTo(minute: 2);
        await admin.AssertOkAsync(ApplicationUrl(agentId, "suspend"), new { note = "  Missed three pickups  " });
        MoveClockTo(minute: 3);
        await admin.AssertOkAsync(ApplicationUrl(agentId, "reactivate"));

        Assert.Equal(
            [
                new RecordRow(At(3), "Admin", adminId, "AgentReactivated", null, null, null, agentId),
                new RecordRow(
                    At(2), "Admin", adminId, "AgentSuspended", null, null, null, agentId,
                    Note: "Missed three pickups"),
                new RecordRow(At(1), "Admin", adminId, "ApplicationApproved", null, null, null, agentId)
            ],
            await EntriesAboutAsync(admin, agentId));
    }

    [Fact]
    public async Task Rejecting_an_application_leaves_one_entry()
    {
        var adminId = await _factory.CreateAdminAsync();
        using var admin = _factory.CreateClientFor(adminId);
        var applicantId = await _factory.CreateApplicantAsync();

        MoveClockTo(minute: 7);
        await admin.AssertOkAsync(ApplicationUrl(applicantId, "reject"));
        using var again = await admin.PostAsync(ApplicationUrl(applicantId, "reject"), null);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(
            [new RecordRow(At(7), "Admin", adminId, "ApplicationRejected", null, null, null, applicantId)],
            await EntriesAboutAsync(admin, applicantId));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"note":null}""")]
    [InlineData("""{"note":"   "}""")]
    public async Task Suspending_without_a_note_is_refused_and_changes_nothing(string body)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();

        using var response = await admin.PostAsync(
            ApplicationUrl(agentId, "suspend"), new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertNoteRequiredAsync(response);
        Assert.Equal(DeliveryAgentStatus.Available, await AgentStatusAsync(agentId));
        Assert.Empty(await EntriesAboutAsync(admin, agentId));
    }

    [Fact]
    public async Task Suspending_with_no_body_at_all_is_refused_and_changes_nothing()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();

        using var response = await admin.PostAsync(ApplicationUrl(agentId, "suspend"), null);

        await AssertNoteRequiredAsync(response);
        Assert.Equal(DeliveryAgentStatus.Available, await AgentStatusAsync(agentId));
    }

    /// <summary>The note is checked before the person is looked at.</summary>
    [Fact]
    public async Task A_missing_note_is_refused_for_an_unknown_user_and_for_a_busy_agent()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);

        using var unknown = await admin.PostAsJsonAsync(ApplicationUrl(999999, "suspend"), new { });
        using var busy = await admin.PostAsJsonAsync(
            ApplicationUrl(_factory.BusyDeliveryAgentUserId, "suspend"), new { });

        await AssertNoteRequiredAsync(unknown);
        await AssertNoteRequiredAsync(busy);
    }

    [Theory]
    [InlineData(500, HttpStatusCode.OK)]
    [InlineData(501, HttpStatusCode.BadRequest)]
    public async Task A_note_holds_at_most_500_characters(int length, HttpStatusCode expected)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();

        using var response = await admin.PostAsJsonAsync(
            ApplicationUrl(agentId, "suspend"), new { note = new string('a', length) });

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(
            expected == HttpStatusCode.OK ? DeliveryAgentStatus.Suspended : DeliveryAgentStatus.Available,
            await AgentStatusAsync(agentId));
    }

    [Fact]
    public async Task An_entry_about_a_deleted_person_still_names_them()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync("Gone Agent");
        await admin.AssertOkAsync(ApplicationUrl(agentId, "suspend"), new { note = "Left the platform" });

        using (var scope = _factory.Services.CreateScope())
        {
            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            Assert.True((await capabilities.SoftDeleteUserAsync(agentId, "test")).IsSuccess);
        }

        var body = await admin.GetFromJsonAsync<JsonElement>($"/api/record?personId={agentId}");

        var entry = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal("Gone Agent", entry.GetProperty("personName").GetString());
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

    private static string ApplicationUrl(int userId, string action) =>
        $"/api/delivery-agent-applications/{userId}/{action}";

    private static async Task<IReadOnlyList<RecordRow>> EntriesAboutAsync(HttpClient admin, int personId) =>
        (await admin.ReadRecordAsync()).Where(entry => entry.PersonId == personId).ToList();

    private static async Task AssertNoteRequiredAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("NoteRequired", problem.GetProperty("errorCode").GetString());
    }

    private async Task<DeliveryAgentStatus?> AgentStatusAsync(int agentId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Users
            .Where(user => user.Id == agentId)
            .Select(user => user.DeliveryAgentStatus)
            .SingleAsync();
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
