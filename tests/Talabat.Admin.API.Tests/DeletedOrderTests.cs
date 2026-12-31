using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Abstractions;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Admin.API.Tests;

/// <summary>P8-T3: a deleted account does not undo an order; a deleted order is gone from the Admin's reads.</summary>
public sealed class DeletedOrderTests : IClassFixture<AdminWebApplicationFactory>
{
    private readonly AdminWebApplicationFactory _factory;

    public DeletedOrderTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
    }

    [Fact]
    public async Task A_deleted_customer_is_still_named_and_a_deleted_order_is_neither_listed_nor_found()
    {
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        var customerId = await _factory.CreateCustomerAsync("Gone Customer");
        var keptId = await _factory.PlaceOrderAsync();
        var deletedId = await _factory.PlaceOrderAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
            var kept = await db.Orders.SingleAsync(order => order.Id == keptId);
            db.Entry(kept).Property(order => order.CustomerId).CurrentValue = customerId;
            var deleted = await db.Orders.SingleAsync(order => order.Id == deletedId);
            db.Entry(deleted).Property(order => order.IsDeleted).CurrentValue = true;
            await db.SaveChangesAsync();

            var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
            Assert.True((await capabilities.SoftDeleteUserAsync(customerId, "test")).IsSuccess);
        }

        var page = await admin.GetJsonAsync("/api/orders?pageSize=50");

        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(
            (keptId, "Gone Customer"),
            (row.GetProperty("id").GetInt32(), row.GetProperty("customerName").GetString()));
        Assert.Equal(1, page.GetProperty("totalCount").GetInt32());

        var details = await admin.GetJsonAsync($"/api/orders/{keptId}");
        Assert.Equal("Gone Customer", details.GetProperty("customer").GetProperty("fullName").GetString());

        using var gone = await admin.GetAsync($"/api/orders/{deletedId}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        var problem = await gone.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("OrderNotFound", problem.GetProperty("errorCode").GetString());
    }
}
