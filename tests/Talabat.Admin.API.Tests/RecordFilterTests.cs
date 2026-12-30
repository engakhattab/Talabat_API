using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Talabat.Admin.API.Tests.Infrastructure;

namespace Talabat.Admin.API.Tests;

/// <summary>P8-T2, spec 014 "The Record": the list filtered by person, order, restaurant, action and dates.</summary>
public sealed class RecordFilterTests : IClassFixture<RecordFilterTests.FourEntries>
{
    private readonly FourEntries _record;

    public RecordFilterTests(FourEntries record)
    {
        _record = record;
    }

    [Fact]
    public async Task A_person_matches_what_they_did_and_what_was_done_about_them()
    {
        Assert.Equal(
            ["AgentSuspended", "OrderAccepted"], await ActionsAsync($"personId={_record.FirstAdminId}"));
        Assert.Equal(
            ["AgentReactivated", "OrderRejected"], await ActionsAsync($"personId={_record.SecondAdminId}"));
        Assert.Equal(
            ["AgentReactivated", "AgentSuspended"], await ActionsAsync($"personId={_record.AgentId}"));
    }

    [Fact]
    public async Task An_order_and_a_restaurant_match_their_own_entries()
    {
        Assert.Equal(["OrderAccepted"], await ActionsAsync($"orderId={_record.AcceptedOrderId}"));
        Assert.Equal(["OrderRejected"], await ActionsAsync("restaurantId=2"));
    }

    [Fact]
    public async Task An_action_matches_only_that_action()
    {
        Assert.Equal(["AgentSuspended"], await ActionsAsync("action=AgentSuspended"));
    }

    [Theory]
    [InlineData("from=2026-12-30T11:00:00Z", new[] { "AgentReactivated", "AgentSuspended", "OrderRejected" })]
    [InlineData("to=2026-12-30T11:00:00Z", new[] { "OrderAccepted" })]
    [InlineData("from=2026-12-30T13:00:00%2B02:00", new[] { "AgentReactivated", "AgentSuspended", "OrderRejected" })]
    [InlineData("from=2026-12-30T11:00:00", new[] { "AgentReactivated", "AgentSuspended", "OrderRejected" })]
    [InlineData("to=2026-12-30T11:00:00", new[] { "OrderAccepted" })]
    [InlineData("from=2026-12-30T11:00:00Z&to=2026-12-30T13:00:00Z", new[] { "AgentSuspended", "OrderRejected" })]
    public async Task Dates_run_from_an_instant_up_to_but_not_including_another(string filter, string[] expected)
    {
        Assert.Equal(expected, await ActionsAsync(filter));
    }

    [Fact]
    public async Task Filters_narrow_each_other()
    {
        Assert.Equal(
            ["OrderAccepted"], await ActionsAsync($"personId={_record.FirstAdminId}&action=OrderAccepted"));
        Assert.Empty(await ActionsAsync("restaurantId=1&from=2026-12-30T11:00:00Z"));

        using var admin = _record.Factory.CreateClientFor(_record.FirstAdminId);
        var page = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/record?personId={_record.AgentId}&pageSize=1");
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
    }

    [Theory]
    [InlineData("Nonsense")]
    [InlineData("99")]
    public async Task An_unknown_action_is_refused(string action)
    {
        using var admin = _record.Factory.CreateClientFor(_record.FirstAdminId);

        using var response = await admin.GetAsync($"/api/record?action={action}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_entry_names_who_did_it_to_whom_and_at_which_restaurant()
    {
        using var admin = _record.Factory.CreateClientFor(_record.FirstAdminId);

        var body = await admin.GetFromJsonAsync<JsonElement>("/api/record");
        var names = body.GetProperty("items").EnumerateArray()
            .Select(entry => (
                entry.GetProperty("action").GetString(),
                entry.GetProperty("actorName").GetString(),
                entry.GetProperty("personName").GetString(),
                entry.GetProperty("restaurantName").GetString()))
            .ToList();

        Assert.Equal(
            [
                ("AgentReactivated", "Nadia Second", "Omar Agent", null),
                ("AgentSuspended", "Mona First", "Omar Agent", null),
                ("OrderRejected", "Nadia Second", null, "Nile Pizza"),
                ("OrderAccepted", "Mona First", null, "Cairo Grill")
            ],
            names);
    }

    private async Task<IReadOnlyList<string>> ActionsAsync(string filter)
    {
        using var admin = _record.Factory.CreateClientFor(_record.FirstAdminId);
        return (await admin.ReadRecordAsync(filter)).Select(entry => entry.Action).ToList();
    }

    /// <summary>
    /// A database holding four entries, an hour apart from 10:00: the first Admin accepts an order of restaurant 1, the
    /// second rejects one of restaurant 2, the first suspends an agent and the second reactivates them.
    /// </summary>
    public sealed class FourEntries : IAsyncLifetime
    {
        public AdminWebApplicationFactory Factory { get; } = new();

        public int FirstAdminId { get; private set; }

        public int SecondAdminId { get; private set; }

        public int AgentId { get; private set; }

        public int AcceptedOrderId { get; private set; }

        public async Task InitializeAsync()
        {
            using var _ = Factory.CreateClient();
            FirstAdminId = await Factory.CreateAdminAsync("Mona First");
            SecondAdminId = await Factory.CreateAdminAsync("Nadia Second");
            AgentId = await Factory.CreateAvailableAgentAsync("Omar Agent");
            using var first = Factory.CreateClientFor(FirstAdminId);
            using var second = Factory.CreateClientFor(SecondAdminId);
            var agent = $"/api/delivery-agent-applications/{AgentId}";

            At(hour: 10);
            AcceptedOrderId = await Factory.PlaceOrderAsync();
            await first.AssertOkAsync($"/api/orders/{AcceptedOrderId}/accept");

            At(hour: 11);
            var rejected = await Factory.PlaceOrderAsync(restaurantId: 2);
            await second.AssertOkAsync($"/api/orders/{rejected}/reject", new { reasonCode = "RestaurantBusy" });

            At(hour: 12);
            await first.AssertOkAsync($"{agent}/suspend", new { note = "Missed three pickups" });
            At(hour: 13);
            await second.AssertOkAsync($"{agent}/reactivate");
        }

        public async Task DisposeAsync() => await Factory.DisposeAsync();

        private void At(int hour) => Factory.Clock.Set(new DateTime(2026, 12, 30, hour, 0, 0, DateTimeKind.Utc));
    }
}
