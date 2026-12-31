using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.DeliveryAgents.SendAgent;
using Talabat.Delivery.API.Tests.Infrastructure;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Delivery.API.Tests;

/// <summary>
/// P8-T5a, spec 014 "Acting for others": what the agent an Admin sent finds in their app, and that they can still give
/// the delivery back.
/// </summary>
public sealed class SentAgentTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SentAgentTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Fact]
    public async Task A_sent_delivery_is_the_agents_active_one_and_they_can_release_it()
    {
        var agentId = await _factory.CreateApprovedAgentAsync();
        using var agent = _factory.CreateAgentClient(agentId);
        await AssertStatusAsync(HttpStatusCode.NoContent, agent.PutAsync("/api/agent/status/online", null));
        var deliveryId = await _factory.CreatePendingDeliveryAsync();

        await SendFromTheAdminAsync(deliveryId, agentId);

        using var active = await ReadAsync(agent, "/api/agent/deliveries/active");
        Assert.Equal(deliveryId, active.RootElement.GetProperty("id").GetInt32());

        await AssertStatusAsync(HttpStatusCode.OK, agent.PostAsync($"/api/agent/deliveries/{deliveryId}/release", null));

        using var pending = await ReadAsync(agent, "/api/agent/deliveries/pending");
        Assert.Contains(
            pending.RootElement.EnumerateArray(), item => item.GetProperty("id").GetInt32() == deliveryId);
        using var status = await ReadAsync(agent, "/api/agent/status");
        Assert.Equal("Available", status.RootElement.GetProperty("status").GetString());
    }

    // The Admin's route lives on the Admin host; the same use case runs here directly.
    private async Task SendFromTheAdminAsync(int deliveryId, int agentId)
    {
        var adminId = await TestAdmin.AddAsync(_factory.Services);
        using var scope = _factory.Services.CreateScope();
        var orderId = await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Deliveries
            .Where(delivery => delivery.Id == deliveryId)
            .Select(delivery => delivery.OrderId)
            .SingleAsync();

        var result = await scope.ServiceProvider.GetRequiredService<SendAgentHandler>()
            .Handle(new SendAgentCommand(orderId, adminId, agentId, ReleaseAgentId: null));

        Assert.True(result.IsSuccess, result.Error?.Code);
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {response.StatusCode}: {body}");
        return JsonDocument.Parse(body);
    }

    private static async Task AssertStatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(
            response.StatusCode == expected,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }
}
