using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T2, ADR-0003: no action without its entry. The database is made to refuse every new entry, so each Admin action
/// must leave everything as it was. In a class of its own, so no other test meets the refusing database.
/// </summary>
public sealed class RecordAtomicityTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public RecordAtomicityTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("reject")]
    [InlineData("start-preparing")]
    [InlineData("mark-ready")]
    [InlineData("cancel")]
    [InlineData("release-agent")]
    [InlineData("approve")]
    [InlineData("reject-application")]
    [InlineData("suspend")]
    [InlineData("reactivate")]
    public async Task An_action_whose_entry_cannot_be_saved_does_not_happen(string action)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var target = await ArrangeAsync(admin, action);
        var before = await ReadStateAsync(target);

        await ExecuteAsync("ALTER TABLE [RecordEntries] WITH NOCHECK ADD CONSTRAINT [CK_Test_RefuseEntries] CHECK ([Id] < 0)");
        try
        {
            using var response = target.Body is null
                ? await admin.PostAsync(target.Url, null)
                : await admin.PostAsJsonAsync(target.Url, target.Body);

            Assert.False(response.IsSuccessStatusCode, $"{action} answered {response.StatusCode}.");
            Assert.Equal(before, await ReadStateAsync(target));
        }
        finally
        {
            await ExecuteAsync("ALTER TABLE [RecordEntries] DROP CONSTRAINT [CK_Test_RefuseEntries]");
        }
    }

    private sealed record Target(string Url, object? Body, int? OrderId = null, int? PersonId = null);

    private async Task<Target> ArrangeAsync(HttpClient admin, string action)
    {
        if (action is "approve" or "reject-application" or "suspend" or "reactivate")
        {
            return await ArrangePersonAsync(admin, action);
        }

        var orderId = await _factory.PlaceOrderAsync();
        var order = $"/api/orders/{orderId}";

        if (action is "start-preparing" or "mark-ready" or "cancel" or "release-agent")
        {
            await admin.AssertOkAsync($"{order}/accept");
        }

        if (action is "cancel" or "release-agent")
        {
            await _factory.ClaimWithoutRecordingAsync(orderId, await _factory.CreateAvailableAgentAsync());
        }

        object? body = action switch
        {
            "reject" => new { reasonCode = "RestaurantBusy" },
            "cancel" => new { reasonCode = "CustomerRequested" },
            _ => null
        };
        return new Target($"{order}/{action}", body, orderId);
    }

    private async Task<Target> ArrangePersonAsync(HttpClient admin, string action)
    {
        var personId = action is "approve" or "reject-application"
            ? await _factory.CreateApplicantAsync()
            : await _factory.CreateAvailableAgentAsync();
        var url = $"/api/delivery-agent-applications/{personId}";
        var suspendBody = new { note = "Missed three pickups" };

        if (action == "reactivate")
        {
            await admin.AssertOkAsync($"{url}/suspend", suspendBody);
        }

        return new Target(
            $"{url}/{(action == "reject-application" ? "reject" : action)}",
            action == "suspend" ? suspendBody : null,
            PersonId: personId);
    }

    /// <summary>Everything an action could have changed, as one comparable text.</summary>
    private async Task<string> ReadStateAsync(Target target)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();

        var fulfillment = await db.OrderFulfillments.AsNoTracking()
            .Where(item => item.OrderId == target.OrderId)
            .Select(item => item.Status.ToString())
            .SingleOrDefaultAsync();
        var delivery = await db.Deliveries.AsNoTracking()
            .SingleOrDefaultAsync(item => item.OrderId == target.OrderId);
        var agentId = delivery?.AssignedAgentId ?? target.PersonId;
        var person = agentId is null ? null : await users.FindByIdAsync(agentId.Value.ToString());
        var isAgent = person is not null && await users.IsInRoleAsync(person, "DeliveryAgent");

        return $"{fulfillment}|{delivery?.Status}|{delivery?.AssignedAgentId}|"
            + $"{person?.AgentApprovalStatus}|{person?.DeliveryAgentStatus}|{isAgent}|{person?.SecurityStamp}";
    }

    private async Task ExecuteAsync(string sql)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Database.ExecuteSqlRawAsync(sql);
    }
}
