using System.Net;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.StartPreparing;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// P8-T4b, spec 014 "Stuck Orders and Handling": which Admin is looking after a Stuck Order, as
/// <c>GET /api/orders/stuck</c> shows it.
/// </summary>
public sealed class HandlingTests : IClassFixture<AdminWebApplicationFactory>
{
    private const string Nadia = "Nadia Adel";
    private const string Omar = "Omar Samir";

    private static readonly DateTime Evening = new(2026, 12, 30, 19, 0, 0, DateTimeKind.Utc);

    private readonly AdminWebApplicationFactory _factory;

    public HandlingTests(AdminWebApplicationFactory factory)
    {
        _factory = factory;
        using var _ = factory.CreateClient();
        MoveClockTo(minute: 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Starting_to_prepare_a_slow_order_puts_the_admins_name_on_it(bool someoneElseHasIt)
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/release-agent");
            Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        }

        MoveClockTo(minute: 36);
        await omar.AssertOkAsync($"/api/orders/{orderId}/start-preparing");

        Assert.Equal((omarId, Omar), await HandlerOfAsync(nadia, orderId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Releasing_the_agent_of_a_slow_order_puts_the_admins_name_on_it(bool someoneElseHasIt)
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
            Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        }

        MoveClockTo(minute: 36);
        await omar.AssertOkAsync($"/api/orders/{orderId}/release-agent");

        Assert.Equal((omarId, Omar), await HandlerOfAsync(nadia, orderId));
    }

    // Claimed at 2, so an agent who is not there is stuck from the moment the food is ready.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Marking_a_slow_order_ready_without_its_agent_there_puts_the_admins_name_on_it(
        bool someoneElseHasIt)
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (omarId, omar) = await AdminAsync(Omar);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        if (someoneElseHasIt)
        {
            await nadia.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
            Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        }
        else
        {
            await KitchenStartsPreparingAsync(orderId);
        }

        MoveClockTo(minute: 36);
        await omar.AssertOkAsync($"/api/orders/{orderId}/mark-ready");

        Assert.Equal((omarId, Omar), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task A_refused_action_puts_no_name_on_the_order()
    {
        var (_, nadia) = await AdminAsync(Nadia);
        var (orderId, _) = await ClaimedOrderAsync();
        await KitchenStartsPreparingAsync(orderId);
        MoveClockTo(minute: 35);

        using var refused = await nadia.PostAsync($"/api/orders/{orderId}/start-preparing", null);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task Handling_ends_15_minutes_after_the_last_step_and_another_step_starts_them_again()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        await nadia.AssertOkAsync($"/api/orders/{orderId}/start-preparing");
        MoveClockTo(minute: 45);
        await nadia.AssertOkAsync($"/api/orders/{orderId}/release-agent");

        _factory.Clock.Set(At(60).AddTicks(-1));
        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
        MoveClockTo(minute: 60);
        Assert.Equal((null, null), await HandlerOfAsync(nadia, orderId));
    }

    [Fact]
    public async Task The_kitchen_starting_a_slow_order_leaves_the_admins_name_on_it()
    {
        var (nadiaId, nadia) = await AdminAsync(Nadia);
        var (orderId, _) = await ClaimedOrderAsync();
        MoveClockTo(minute: 35);
        await nadia.AssertOkAsync($"/api/orders/{orderId}/release-agent");

        MoveClockTo(minute: 36);
        await KitchenStartsPreparingAsync(orderId);

        Assert.Equal((nadiaId, Nadia), await HandlerOfAsync(nadia, orderId));
    }

    private static DateTime At(int minute) => Evening.AddMinutes(minute);

    private void MoveClockTo(int minute) => _factory.Clock.Set(At(minute));

    private async Task<(int Id, HttpClient Client)> AdminAsync(string fullName)
    {
        var id = await _factory.CreateAdminAsync(fullName);
        return (id, _factory.CreateClientFor(id));
    }

    // Placed at 0 by restaurant 1 and accepted at 1: a slow kitchen from 31.
    private async Task<int> AcceptedOrderAsync()
    {
        MoveClockTo(minute: 0);
        var orderId = await _factory.PlaceOrderAsync();
        MoveClockTo(minute: 1);
        using var admin = _factory.CreateClientFor(_factory.AdminUserId);
        await admin.AssertOkAsync($"/api/orders/{orderId}/accept");
        return orderId;
    }

    // Then claimed at 2.
    private async Task<(int OrderId, int AgentId)> ClaimedOrderAsync()
    {
        var orderId = await AcceptedOrderAsync();
        var agentId = await _factory.CreateAvailableAgentAsync();
        MoveClockTo(minute: 2);
        await _factory.ClaimAsync(orderId, agentId);
        return (orderId, agentId);
    }

    private Task KitchenStartsPreparingAsync(int orderId) =>
        _factory.RunAsync<StartPreparingHandler, PreparingOrder>(
            handler => handler.Handle(new StartPreparingCommand(orderId, new FulfillmentActor.Restaurant(1))));

    /// <summary>The name on the order's row of the list of Stuck Orders, which it must have.</summary>
    private static async Task<(int? Id, string? FullName)> HandlerOfAsync(HttpClient admin, int orderId)
    {
        var row = await StuckRowAsync(admin, orderId);
        Assert.NotNull(row);
        var id = row.Value.GetProperty("handledById");
        return (
            id.ValueKind == JsonValueKind.Null ? null : id.GetInt32(),
            row.Value.GetProperty("handledByName").GetString());
    }

    private static async Task<JsonElement?> StuckRowAsync(HttpClient admin, int orderId)
    {
        for (var page = 1; ; page++)
        {
            var items = (await admin.GetJsonAsync($"/api/orders/stuck?page={page}&pageSize=50"))
                .GetProperty("items").EnumerateArray().ToList();
            if (items.Count == 0)
            {
                return null;
            }

            foreach (var row in items.Where(row => row.GetProperty("id").GetInt32() == orderId))
            {
                return row;
            }
        }
    }
}
