using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// P8-T2, spec 014 "The Record", ADR-0003: every claim and release by a Delivery Agent is kept, in the transaction of
/// the claim or release itself. Actor 2 is a Delivery Agent; action 6 is a claim and 7 a release.
/// </summary>
public sealed class RecordOfClaimsTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly CustomWebApplicationFactory _factory;

    public RecordOfClaimsTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Fact]
    public async Task A_claim_and_a_release_each_leave_one_entry_with_the_agent()
    {
        var (agentId, client, deliveryId, orderId) = await ArrangeAsync();
        using var agent = client;

        MoveClockTo(minute: 2);
        await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync(Url(deliveryId, "assign"), null));
        MoveClockTo(minute: 5);
        await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync(Url(deliveryId, "release"), null));

        Assert.Equal(
            [
                new StoredEntry(At(2), 2, agentId, 6, orderId, deliveryId, 1, agentId),
                new StoredEntry(At(5), 2, agentId, 7, orderId, deliveryId, 1, agentId)
            ],
            await StoredEntry.ReadOfOrderAsync(_factory.Services, orderId));
    }

    [Fact]
    public async Task A_refused_claim_leaves_no_entry()
    {
        var (firstAgentId, first, deliveryId, orderId) = await ArrangeAsync();
        using var firstAgent = first;
        var (_, second, _, _) = await ArrangeAsync();
        using var secondAgent = second;
        await AssertStatusAsync(HttpStatusCode.OK, firstAgent.PostAsync(Url(deliveryId, "assign"), null));

        await AssertStatusAsync(HttpStatusCode.Conflict, secondAgent.PostAsync(Url(deliveryId, "assign"), null));

        var entry = Assert.Single(await StoredEntry.ReadOfOrderAsync(_factory.Services, orderId));
        Assert.Equal(firstAgentId, entry.ActorId);
    }

    [Theory]
    [InlineData("assign")]
    [InlineData("release")]
    public async Task A_claim_or_release_whose_entry_cannot_be_saved_does_not_happen(string action)
    {
        var (agentId, client, deliveryId, _) = await ArrangeAsync();
        using var agent = client;
        if (action == "release")
        {
            await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync(Url(deliveryId, "assign"), null));
        }

        var before = await ReadStateAsync(deliveryId, agentId);
        await ExecuteAsync("ALTER TABLE [RecordEntries] WITH NOCHECK ADD CONSTRAINT [CK_Test_RefuseEntries] CHECK ([Id] < 0)");
        try
        {
            using var response = await agent.PostAsync(Url(deliveryId, action), null);

            Assert.False(response.IsSuccessStatusCode, $"{action} answered {response.StatusCode}.");
            Assert.Equal(before, await ReadStateAsync(deliveryId, agentId));
        }
        finally
        {
            await ExecuteAsync("ALTER TABLE [RecordEntries] DROP CONSTRAINT [CK_Test_RefuseEntries]");
        }
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private static string Url(int deliveryId, string action) => $"/api/agent/deliveries/{deliveryId}/{action}";

    private async Task<(int AgentId, HttpClient Agent, int DeliveryId, int OrderId)> ArrangeAsync()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        var deliveryId = await _factory.CreatePendingDeliveryAsync();
        var agent = _factory.CreateAgentClient(agentId);
        await AssertStatusAsync(HttpStatusCode.NoContent, agent.PutAsync("/api/agent/status/online", null));

        using var scope = _factory.Services.CreateScope();
        var orderId = await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Deliveries
            .Where(delivery => delivery.Id == deliveryId)
            .Select(delivery => delivery.OrderId)
            .SingleAsync();
        return (agentId, agent, deliveryId, orderId);
    }

    private static async Task AssertStatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(
            response.StatusCode == expected,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private async Task<string> ReadStateAsync(int deliveryId, int agentId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var delivery = await db.Deliveries.AsNoTracking().SingleAsync(item => item.Id == deliveryId);
        var agent = await db.Users.AsNoTracking().SingleAsync(user => user.Id == agentId);
        return $"{delivery.Status}|{delivery.AssignedAgentId}|{agent.DeliveryAgentStatus}";
    }

    private async Task ExecuteAsync(string sql)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Database.ExecuteSqlRawAsync(sql);
    }
}
