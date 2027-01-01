using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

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
    [InlineData("send-agent")]
    [InlineData("replace-agent")]
    [InlineData("fail-delivery")]
    [InlineData("deliver")]
    [InlineData("resolution")]
    [InlineData("approve")]
    [InlineData("reject-application")]
    [InlineData("suspend")]
    [InlineData("reactivate")]
    public async Task An_action_whose_entry_cannot_be_saved_does_not_happen(string action)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var target = await ArrangeAsync(admin, action);
        var before = await ReadStateAsync(target);

        await using var refusing = await RefusingRecord.StartAsync(_factory.Services);
        using var response = target.Body is null
            ? await admin.PostAsync(target.Url, null)
            : await admin.PostAsJsonAsync(target.Url, target.Body);

        Assert.False(response.IsSuccessStatusCode, $"{action} answered {response.StatusCode}.");
        Assert.Equal(before, await ReadStateAsync(target));
    }

    // SentAgentId is the second agent of a replacement; PersonId, and a delivery's agent, cover the first.
    private sealed record Target(
        string Url, object? Body, int? OrderId = null, int? PersonId = null, int? SentAgentId = null);

    private async Task<Target> ArrangeAsync(HttpClient admin, string action)
    {
        if (action is "approve" or "reject-application" or "suspend" or "reactivate")
        {
            return await ArrangePersonAsync(admin, action);
        }

        if (action is "fail-delivery" or "deliver" or "resolution")
        {
            return await ArrangeEndAsync(action);
        }

        var orderId = await _factory.PlaceOrderAsync();
        var order = $"/api/orders/{orderId}";

        if (action is "start-preparing" or "mark-ready" or "cancel" or "release-agent" or "send-agent"
            or "replace-agent")
        {
            await admin.AssertOkAsync($"{order}/accept");
        }

        if (action is "cancel" or "release-agent" or "replace-agent")
        {
            await _factory.ClaimWithoutRecordingAsync(orderId, await _factory.CreateAvailableAgentAsync());
        }

        if (action is "send-agent" or "replace-agent")
        {
            return await ArrangeSendAsync(orderId, action == "replace-agent");
        }

        object? body = action switch
        {
            "reject" => new { reasonCode = "RestaurantBusy" },
            "cancel" => new { reasonCode = "CustomerRequested" },
            _ => null
        };
        return new Target($"{order}/{action}", body, orderId);
    }

    private async Task<Target> ArrangeSendAsync(int orderId, bool replacing)
    {
        using var scope = _factory.Services.CreateScope();
        int? holderId = replacing
            ? await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Deliveries
                .Where(delivery => delivery.OrderId == orderId)
                .Select(delivery => delivery.AssignedAgentId)
                .SingleAsync()
            : null;
        var agentId = await _factory.CreateSeenAgentAsync();

        return new Target(
            $"/api/orders/{orderId}/send-agent",
            new { agentId, releaseAgentId = holderId },
            orderId,
            PersonId: replacing ? null : agentId,
            SentAgentId: replacing ? agentId : null);
    }

    private async Task<Target> ArrangeEndAsync(string action)
    {
        var (orderId, agentId) = await _factory.OrderWithAgentAsync();
        if (action == "resolution")
        {
            await _factory.FailAsync(orderId, agentId);
        }

        object body = action switch
        {
            "fail-delivery" => new { reasonCode = "CustomerUnreachable", note = "Phone died" },
            "deliver" => new { note = "The customer has the food" },
            _ => new { outcome = "CustomerReordered" }
        };
        return new Target($"/api/orders/{orderId}/{action}", body, orderId);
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

        var sent = target.SentAgentId is null ? null : await users.FindByIdAsync(target.SentAgentId.Value.ToString());

        return $"{fulfillment}|{delivery?.Status}|{delivery?.AssignedAgentId}|"
            + $"{person?.AgentApprovalStatus}|{person?.DeliveryAgentStatus}|{isAgent}|{person?.SecurityStamp}|"
            + $"{sent?.DeliveryAgentStatus}|"
            + $"{delivery?.ResolutionOutcome}|{delivery?.ResolutionNote}|{delivery?.ResolvedAt:O}";
    }
}
