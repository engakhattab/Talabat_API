using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.DeliveryManagement;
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

    [Fact]
    public async Task A_deleted_order_cannot_be_taken()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        // Past the Acceptance Deadline.
        _factory.Clock.Set(_factory.Clock.UtcNow.AddHours(1));
        await MarkDeletedAsync("Orders", "Id", orderId);

        using var refused = await admin.PostAsJsonAsync($"/api/orders/{orderId}/handling", new { });

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("OrderNotFound", problem.GetProperty("errorCode").GetString());
    }

    // As with release-agent: a deleted agent can't be freed, so nobody can be sent in their place.
    [Fact]
    public async Task A_deleted_agent_cannot_be_replaced()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var holderId = await _factory.CreateAvailableAgentAsync("Gone Agent");
        var agentId = await _factory.CreateSeenAgentAsync();
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        await _factory.ClaimAsync(orderId, holderId);
        using (var scope = _factory.Services.CreateScope())
        {
            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            Assert.True((await capabilities.SoftDeleteUserAsync(holderId, "test")).IsSuccess);
        }

        using var refused = await admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/send-agent", new { agentId, releaseAgentId = holderId });

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("UserNotFound", problem.GetProperty("errorCode").GetString());
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal(holderId, order.GetProperty("agent").GetProperty("id").GetInt32());
    }

    // Ending a delivery frees its agent, and a deleted one can't be.
    [Theory]
    [InlineData("fail-delivery")]
    [InlineData("deliver")]
    public async Task A_deleted_agents_delivery_cannot_be_ended(string action)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var (orderId, agentId) = await _factory.OrderWithAgentAsync(agentName: "Gone Agent");
        using (var scope = _factory.Services.CreateScope())
        {
            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            Assert.True((await capabilities.SoftDeleteUserAsync(agentId, "test")).IsSuccess);
        }

        using var refused = await admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/{action}", new { reasonCode = "CustomerUnreachable", note = "Phone died" });

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("UserNotFound", problem.GetProperty("errorCode").GetString());
        var order = await admin.GetJsonAsync($"/api/orders/{orderId}");
        Assert.Equal("PickedUp", order.GetProperty("delivery").GetProperty("status").GetString());
    }

    // The agent delivered it before they were deleted. What the Admin must learn is that it is over.
    [Theory]
    [InlineData("fail-delivery")]
    [InlineData("deliver")]
    public async Task A_deleted_agents_delivery_that_is_over_is_refused_as_over(string action)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var (orderId, agentId) = await _factory.OrderWithAgentAsync(DeliveryStatus.OutForDelivery, "Gone Agent");
        await _factory.DeliverAsync(orderId, agentId);
        using (var scope = _factory.Services.CreateScope())
        {
            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            Assert.True((await capabilities.SoftDeleteUserAsync(agentId, "test")).IsSuccess);
        }

        using var refused = await admin.PostAsJsonAsync(
            $"/api/orders/{orderId}/{action}", new { reasonCode = "CustomerUnreachable", note = "Phone died" });

        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            (HttpStatusCode.Conflict, "DeliveryTerminalStateException"),
            (refused.StatusCode, problem.GetProperty("errorCode").GetString()));
    }

    [Fact]
    public async Task A_deleted_admin_is_still_named_as_handling_the_order()
    {
        var adminId = await _factory.CreateAdminAsync("Gone Admin");
        using var gone = _factory.CreateClientFor(adminId);
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        await gone.AssertOkAsync($"/api/orders/{orderId}/accept");
        // A slow kitchen, so the step that follows is made while the order is stuck.
        _factory.Clock.Set(_factory.Clock.UtcNow.AddHours(1));
        await gone.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
        using (var scope = _factory.Services.CreateScope())
        {
            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            Assert.True((await capabilities.SoftDeleteUserAsync(adminId, "test")).IsSuccess);
        }

        var row = (await admin.GetJsonAsync("/api/orders/stuck?pageSize=50")).GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == orderId);

        Assert.Equal("Gone Admin", row.GetProperty("handledByName").GetString());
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

    [Theory]
    [InlineData("Orders", "Id")]
    [InlineData("OrderFulfillments", "OrderId")]
    public async Task A_deleted_order_is_not_a_stuck_order(string table, string orderIdColumn)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        // Past the Acceptance Deadline.
        _factory.Clock.Set(_factory.Clock.UtcNow.AddHours(1));
        var (listed, total) = await StuckAsync(admin, orderId);
        Assert.True(listed);

        await MarkDeletedAsync(table, orderIdColumn, orderId);

        Assert.Equal((false, total - 1), await StuckAsync(admin, orderId));
    }

    [Fact]
    public async Task A_deleted_deliverys_problem_is_not_listed()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await PickedUpOrderAsync(admin);
        _factory.Clock.Set(_factory.Clock.UtcNow.AddHours(1));
        var (listed, total) = await StuckAsync(admin, orderId);
        Assert.True(listed);

        await MarkDeletedAsync("Deliveries", "OrderId", orderId);
        try
        {
            Assert.Equal((false, total - 1), await StuckAsync(admin, orderId));
        }
        finally
        {
            // A handed-over order without its delivery has no status, so the list of all orders could not show it.
            await MarkDeletedAsync("Deliveries", "OrderId", orderId, deleted: false);
        }
    }

    [Theory]
    [InlineData("Orders", "Id")]
    [InlineData("OrderFulfillments", "OrderId")]
    public async Task A_deleted_order_is_not_counted_as_moving(string table, string orderIdColumn)
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await _factory.PlaceOrderAsync();
        var placed = await MovingAsync(admin, "placed");

        await MarkDeletedAsync(table, orderIdColumn, orderId);

        Assert.Equal(placed - 1, await MovingAsync(admin, "placed"));
    }

    [Fact]
    public async Task An_order_whose_delivery_is_deleted_is_not_counted_on_the_way()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var orderId = await PickedUpOrderAsync(admin);
        var onTheWay = await MovingAsync(admin, "onTheWay");

        await MarkDeletedAsync("Deliveries", "OrderId", orderId);
        try
        {
            Assert.Equal(onTheWay - 1, await MovingAsync(admin, "onTheWay"));
        }
        finally
        {
            await MarkDeletedAsync("Deliveries", "OrderId", orderId, deleted: false);
        }
    }

    // An order on the way: claimed, cooked and picked up.
    private async Task<int> PickedUpOrderAsync(HttpClient admin)
    {
        var agentId = await _factory.CreateAvailableAgentAsync();
        var orderId = await _factory.PlaceOrderAsync();
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        await _factory.ClaimAsync(orderId, agentId);
        await admin.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
        await admin.AssertOkAsync($"/api/orders/{orderId}/mark-ready");
        await _factory.ArriveAsync(orderId, agentId);
        await _factory.PickUpAsync(orderId, agentId);
        return orderId;
    }

    private static async Task<int> MovingAsync(HttpClient admin, string status) =>
        (await admin.GetJsonAsync("/api/overview")).GetProperty("ordersMoving").GetProperty(status).GetInt32();

    private static async Task<(bool Listed, int Total)> StuckAsync(HttpClient admin, int orderId)
    {
        var page = await admin.GetJsonAsync("/api/orders/stuck?pageSize=50");
        var listed = page.GetProperty("items").EnumerateArray()
            .Any(row => row.GetProperty("id").GetInt32() == orderId);
        return (listed, page.GetProperty("totalCount").GetInt32());
    }

    private static async Task<IReadOnlyList<JsonElement>> RowsAsync(HttpClient admin, int orderId) =>
        (await admin.GetJsonAsync("/api/orders?pageSize=50")).GetProperty("items").EnumerateArray()
            .Where(row => row.GetProperty("id").GetInt32() == orderId)
            .ToList();

    // No use case deletes these rows, so the test writes the flag itself.
    private async Task MarkDeletedAsync(string table, string orderIdColumn, int orderId, bool deleted = true)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var sql = $"UPDATE [{table}] SET [IsDeleted] = {(deleted ? 1 : 0)} WHERE [{orderIdColumn}] = {{0}}";
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(sql, orderId));
    }
}
