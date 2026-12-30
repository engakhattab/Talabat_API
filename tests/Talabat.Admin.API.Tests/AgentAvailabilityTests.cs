using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T1, spec 014 "Availability log", ADR-0004: what an Admin does to an agent is kept as periods too. An Admin's
/// action is not the agent being seen, so these periods have no last-seen time.
/// </summary>
public sealed class AgentAvailabilityTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public AgentAvailabilityTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = _factory.CreateClient();
    }

    [Fact]
    public async Task Approving_suspending_and_reactivating_an_agent_are_kept_as_periods()
    {
        var agentId = _factory.PendingApplicantUserId;
        using var admin = CreateAdminClient();

        foreach (var action in new[] { "approve", "suspend", "reactivate" })
        {
            var response = await admin.PostAsync($"/api/delivery-agent-applications/{agentId}/{action}", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var periods = await ReadPeriodsAsync(agentId);
        Assert.Equal(
            [DeliveryAgentStatus.Offline, DeliveryAgentStatus.Suspended, DeliveryAgentStatus.Offline],
            periods.Select(period => period.State));
        Assert.Equal([periods[1].StartedAt, periods[2].StartedAt, null], periods.Select(period => period.EndedAt));
        Assert.All(periods, period => Assert.Null(period.LastSeenAt));
    }

    [Fact]
    public async Task Rejecting_an_application_starts_no_period()
    {
        using var admin = CreateAdminClient();
        var applicantId = _factory.PendingApplicantForRejectionUserId;

        var response = await admin.PostAsync($"/api/delivery-agent-applications/{applicantId}/reject", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await ReadPeriodsAsync(applicantId));
    }

    private sealed record StoredPeriod(
        DeliveryAgentStatus State,
        DateTime StartedAt,
        DateTime? LastSeenAt,
        DateTime? EndedAt);

    private async Task<IReadOnlyList<StoredPeriod>> ReadPeriodsAsync(int agentId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.Database
            .SqlQuery<StoredPeriod>($"""
                SELECT [State], [StartedAt], [LastSeenAt], [EndedAt]
                FROM [AvailabilityPeriods]
                WHERE [AgentId] = {agentId}
                ORDER BY [Id]
                """)
            .ToListAsync();
    }

    private HttpClient CreateAdminClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, _factory.AdminUserId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "Admin");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "admin.api");
        return client;
    }
}
