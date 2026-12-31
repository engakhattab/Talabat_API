using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Abstractions;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T3: a deleted account does not undo an order, and a deleted order is gone from the Admin's reads. The reads switch
/// the soft-delete filter off for people and state it by hand for the rest, so each part is deleted here on its own.
/// </summary>
public sealed class DeletedOrderTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public DeletedOrderTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Fact]
    public async Task A_deleted_customer_and_a_deleted_agent_are_still_named()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var customerId = await _factory.CreateCustomerAsync("Gone Customer");
        var agentId = await _factory.CreateAvailableAgentAsync("Gone Agent");
        var orderId = await _factory.PlaceOrderForAsync(customerId, (101, "Mixed Grill Plate", 185m, 1));
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        await _factory.ClaimAsync(orderId, agentId);
        using (var scope = _factory.Services.CreateScope())
        {
            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            Assert.True((await capabilities.SoftDeleteUserAsync(customerId, "test")).IsSuccess);
            Assert.True((await capabilities.SoftDeleteUserAsync(agentId, "test")).IsSuccess);
        }

        var row = Assert.Single(await RowsAsync(admin, orderId));
        var details = await admin.GetJsonAsync($"/api/orders/{orderId}");

        Assert.Equal("Gone Customer", row.GetProperty("customerName").GetString());
        Assert.Equal("Gone Agent", row.GetProperty("agentName").GetString());
        Assert.Equal("Gone Customer", details.GetProperty("customer").GetProperty("fullName").GetString());
        Assert.Equal("Gone Agent", details.GetProperty("agent").GetProperty("fullName").GetString());
    }

    [Theory]
    [InlineData("Orders", "Id")]
    [InlineData("OrderFulfillments", "OrderId")]
    public async Task A_deleted_order_is_neither_listed_nor_found(string table, string orderIdColumn)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        Assert.Single(await RowsAsync(admin, orderId));

        await MarkDeletedAsync(table, orderIdColumn, orderId);

        Assert.Empty(await RowsAsync(admin, orderId));
        using var gone = await admin.GetAsync($"/api/orders/{orderId}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        var problem = await gone.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("OrderNotFound", problem.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task A_deleted_delivery_is_not_shown()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var agentId = await _factory.CreateAvailableAgentAsync();
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        await _factory.ClaimAsync(orderId, agentId);
        await admin.AssertOkAsync($"/api/orders/{orderId}/cancel", new { reasonCode = "CustomerRequested" });

        await MarkDeletedAsync("Deliveries", "OrderId", orderId);

        var details = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal(JsonValueKind.Null, details.GetProperty("delivery").ValueKind);
        Assert.Equal(JsonValueKind.Null, details.GetProperty("agent").ValueKind);
        var row = Assert.Single(await RowsAsync(admin, orderId));
        Assert.Equal(JsonValueKind.Null, row.GetProperty("agentId").ValueKind);
    }

    private static async Task<IReadOnlyList<JsonElement>> RowsAsync(HttpClient admin, int orderId) =>
        (await admin.GetJsonAsync("/api/orders?pageSize=50")).GetProperty("items").EnumerateArray()
            .Where(row => row.GetProperty("id").GetInt32() == orderId)
            .ToList();

    // No use case deletes these rows, so the test writes the flag itself.
    private async Task MarkDeletedAsync(string table, string orderIdColumn, int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var sql = $"UPDATE [{table}] SET [IsDeleted] = 1 WHERE [{orderIdColumn}] = {{0}}";
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(sql, orderId));
    }
}
