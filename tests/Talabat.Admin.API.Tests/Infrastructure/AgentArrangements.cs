using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Abstractions;
using Talabat.Application.DeliveryAgents.GoOffline;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests.Infrastructure;

/// <summary>What an agent's app does, and what the database then says about the agent.</summary>
public static class AgentArrangements
{
    /// <summary>The agent's app asks something, at the clock's time.</summary>
    public static async Task SeenAsync(this AdminWebApplicationFactory factory, int agentId)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IAgentLastSeenRecorder>().RecordAsync(agentId);
    }

    /// <summary>An approved, online agent whose app has asked something at the clock's time.</summary>
    public static async Task<int> CreateSeenAgentAsync(
        this AdminWebApplicationFactory factory, string fullName = "Seen Agent")
    {
        var agentId = await factory.CreateAvailableAgentAsync(fullName);
        await factory.SeenAsync(agentId);
        return agentId;
    }

    public static Task GoOfflineAsync(this AdminWebApplicationFactory factory, int agentId) =>
        factory.RunAsync<GoOfflineHandler, bool>(handler => handler.Handle(new GoOfflineCommand(agentId)));

    public static async Task<DeliveryAgentStatus?> AgentStatusAsync(
        this AdminWebApplicationFactory factory, int agentId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Users
            .Where(user => user.Id == agentId)
            .Select(user => user.DeliveryAgentStatus)
            .SingleAsync();
    }
}
