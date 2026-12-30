using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Admin.API.Tests;

public sealed class DeliveryAgentApplicationsTests : IClassFixture<AdminWebApplicationFactory>
{
    // A suspension needs a note (spec 014 "Notes", Q29).
    private static readonly object SuspendBody = new { note = "Missed three pickups" };

    private readonly AdminWebApplicationFactory _factory;

    public DeliveryAgentApplicationsTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = _factory.CreateClient();
    }

    [Fact]
    public async Task Anonymous_request_is_unauthorized()
    {
        using var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/delivery-agent-applications")).StatusCode);
    }

    [Fact]
    public async Task Non_admin_or_missing_scope_is_forbidden()
    {
        using var nonAdmin = CreateClient(_factory.NonAdminUserId, null, "admin.api");
        using var noScope = CreateClient(_factory.AdminUserId, "Admin", "delivery.api");
        Assert.Equal(HttpStatusCode.Forbidden, (await nonAdmin.GetAsync("/api/delivery-agent-applications")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noScope.GetAsync("/api/delivery-agent-applications")).StatusCode);
    }

    [Fact]
    public async Task Suspend_and_reactivate_require_admin_access()
    {
        using var anonymous = _factory.CreateClient();
        using var nonAdmin = CreateClient(_factory.NonAdminUserId, null, "admin.api");
        using var noScope = CreateClient(_factory.AdminUserId, "Admin", "delivery.api");

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync($"/api/delivery-agent-applications/{_factory.ApprovedDeliveryAgentUserId}/suspend", SuspendBody)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await nonAdmin.PostAsJsonAsync($"/api/delivery-agent-applications/{_factory.ApprovedDeliveryAgentUserId}/suspend", SuspendBody)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await noScope.PostAsJsonAsync($"/api/delivery-agent-applications/{_factory.ApprovedDeliveryAgentUserId}/suspend", SuspendBody)).StatusCode);
    }

    [Fact]
    public async Task Admin_can_list_and_read_only_review_fields()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var list = await client.GetFromJsonAsync<JsonElement>("/api/delivery-agent-applications");
        Assert.Contains(list.EnumerateArray(), item => item.GetProperty("userId").GetInt32() == _factory.PendingApplicantForListUserId);

        var response = await client.GetAsync($"/api/delivery-agent-applications/{_factory.PendingApplicantUserId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var details = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Pending Applicant", details.RootElement.GetProperty("fullName").GetString());
        Assert.True(details.RootElement.TryGetProperty("email", out _));
        Assert.True(details.RootElement.TryGetProperty("phoneNumber", out _));
        Assert.False(details.RootElement.TryGetProperty("userType", out _));
        Assert.False(details.RootElement.TryGetProperty("securityStamp", out _));
    }

    [Fact]
    public async Task Admin_can_approve_pending_application_and_sync_role_capability_and_offline_status()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var response = await client.PostAsync($"/api/delivery-agent-applications/{_factory.PendingApplicantUserId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByIdAsync(_factory.PendingApplicantUserId.ToString());
        Assert.Equal(AgentApprovalStatus.Approved, user!.AgentApprovalStatus);
        Assert.Equal(DeliveryAgentStatus.Offline, user.DeliveryAgentStatus);
        Assert.True(user.UserType.HasFlag(UserType.DeliveryAgent));
        Assert.True(await users.IsInRoleAsync(user, "DeliveryAgent"));

        var second = await client.PostAsync($"/api/delivery-agent-applications/{_factory.PendingApplicantUserId}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Admin_can_reject_pending_application_and_rejecting_again_conflicts()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var response = await client.PostAsync($"/api/delivery-agent-applications/{_factory.PendingApplicantForRejectionUserId}/reject", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var second = await client.PostAsync($"/api/delivery-agent-applications/{_factory.PendingApplicantForRejectionUserId}/reject", null);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        var invalid = await client.PostAsync($"/api/delivery-agent-applications/{_factory.RejectedApplicantUserId}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
    }

    [Fact]
    public async Task Admin_can_suspend_and_reactivate_an_approved_agent_without_changing_capability_or_role()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var agentId = _factory.ApprovedDeliveryAgentUserId;

        var approvedList = await client.GetFromJsonAsync<JsonElement>("/api/delivery-agent-applications?status=Approved");
        Assert.Contains(approvedList.EnumerateArray(), item => item.GetProperty("userId").GetInt32() == agentId);

        var suspend = await client.PostAsJsonAsync($"/api/delivery-agent-applications/{agentId}/suspend", SuspendBody);
        Assert.Equal(HttpStatusCode.OK, suspend.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var agent = await users.FindByIdAsync(agentId.ToString());
            Assert.Equal(AgentApprovalStatus.Approved, agent!.AgentApprovalStatus);
            Assert.Equal(DeliveryAgentStatus.Suspended, agent.DeliveryAgentStatus);
            Assert.True(agent.UserType.HasFlag(UserType.DeliveryAgent));
            Assert.True(await users.IsInRoleAsync(agent, "DeliveryAgent"));
        }

        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"/api/delivery-agent-applications/{agentId}/suspend", SuspendBody)).StatusCode);

        var reactivate = await client.PostAsync($"/api/delivery-agent-applications/{agentId}/reactivate", null);
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var agent = await users.FindByIdAsync(agentId.ToString());
            Assert.Equal(DeliveryAgentStatus.Offline, agent!.DeliveryAgentStatus);
            Assert.True(agent.UserType.HasFlag(UserType.DeliveryAgent));
            Assert.True(await users.IsInRoleAsync(agent, "DeliveryAgent"));
        }

        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsync($"/api/delivery-agent-applications/{agentId}/reactivate", null)).StatusCode);
    }

    [Theory]
    [InlineData("PendingApplicantUserId")]
    [InlineData("RejectedApplicantUserId")]
    public async Task Suspend_rejects_non_approved_applicants(string applicantKind)
    {
        var userId = applicantKind == "PendingApplicantUserId"
            ? _factory.PendingApplicantUserId
            : _factory.RejectedApplicantUserId;
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");

        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"/api/delivery-agent-applications/{userId}/suspend", SuspendBody)).StatusCode);
    }

    [Fact]
    public async Task Suspend_rejects_missing_target_safely()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var response = await client.PostAsJsonAsync("/api/delivery-agent-applications/999999/suspend", SuspendBody);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Suspend_rejects_busy_agent_and_preserves_busy_status()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var response = await client.PostAsJsonAsync(
            $"/api/delivery-agent-applications/{_factory.BusyDeliveryAgentUserId}/suspend", SuspendBody);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var agent = await db.Users.SingleAsync(user => user.Id == _factory.BusyDeliveryAgentUserId);
        Assert.Equal(DeliveryAgentStatus.Busy, agent.DeliveryAgentStatus);
    }

    [Fact]
    public async Task CommittedOpenApi_MatchesRuntimeDocument()
    {
        using var client = _factory.CreateClient();
        var runtimeJson = await client.GetStringAsync("/openapi/v1.json");

        OpenApiContract.AssertMatchesCommitted(runtimeJson, "Talabat.Admin.API", "admin-api.json");
    }

    [Fact]
    public async Task Missing_application_returns_problem_details_error_code()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var response = await client.GetAsync("/api/delivery-agent-applications/999999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("DeliveryAgentApplicationNotFound", json.RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Approving_changes_the_applicants_security_stamp()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");
        var applicantId = await _factory.CreateApplicantAsync();
        var before = await SecurityStampAsync(applicantId);

        await client.AssertOkAsync($"/api/delivery-agent-applications/{applicantId}/approve");

        Assert.NotEqual(before, await SecurityStampAsync(applicantId));
    }

    [Fact]
    public async Task Approving_an_unknown_user_is_not_found()
    {
        using var client = CreateClient(_factory.AdminUserId, "Admin", "admin.api");

        var response = await client.PostAsync("/api/delivery-agent-applications/999999/approve", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<string?> SecurityStampAsync(int userId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Users
            .Where(user => user.Id == userId)
            .Select(user => user.SecurityStamp)
            .SingleAsync();
    }

    private HttpClient CreateClient(int subject, string? role, string scope)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, scope);
        if (role is not null) client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, role);
        return client;
    }
}
