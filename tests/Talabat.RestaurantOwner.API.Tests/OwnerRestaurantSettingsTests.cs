using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;
using Talabat.RestaurantOwner.API.Tests.Infrastructure;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// Spec 013 "Open, closed and paused", user stories 33–39, issue #75: the owner pauses and resumes taking new orders and
/// edits the single daily Opening Hours. Open = Listed ∧ within the Opening Hours ∧ not Paused. Each command answers
/// with the restaurant's details as they now are. The clock is fixed at 12:00 Cairo time.
/// </summary>
public sealed class OwnerRestaurantSettingsTests : IClassFixture<OwnerWebApplicationFactory>
{
    private static readonly object EveningHours = new { opensAt = "18:00:00", closesAt = "02:00:00" };

    private readonly OwnerWebApplicationFactory _factory;

    public OwnerRestaurantSettingsTests(OwnerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // ---- Pause and resume --------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_pauses_an_open_restaurant_and_it_is_no_longer_open()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PostAsync(Url(restaurantId, "pause"), null);

        var body = await ReadOkJsonAsync(response);
        Assert.Equal(restaurantId, body.GetProperty("id").GetInt32());
        Assert.True(body.GetProperty("isListed").GetBoolean());
        Assert.True(body.GetProperty("isPaused").GetBoolean());
        Assert.False(body.GetProperty("isOpen").GetBoolean());
        var details = await GetDetailsAsync(client, restaurantId);
        Assert.True(details.GetProperty("isPaused").GetBoolean());
        Assert.False(details.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task My_restaurants_show_a_paused_restaurant_as_paused_and_not_open()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        using var paused = await client.PostAsync(Url(restaurantId, "pause"), null);
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);

        using var response = await client.GetAsync("/api/owner/restaurants");

        var restaurant = Assert.Single((await ReadOkJsonAsync(response)).EnumerateArray());
        Assert.True(restaurant.GetProperty("isListed").GetBoolean());
        Assert.True(restaurant.GetProperty("isPaused").GetBoolean());
        Assert.False(restaurant.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Pausing_a_paused_restaurant_is_fine_and_it_stays_paused()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        using var first = await client.PostAsync(Url(restaurantId, "pause"), null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var second = await client.PostAsync(Url(restaurantId, "pause"), null);

        var body = await ReadOkJsonAsync(second);
        Assert.True(body.GetProperty("isPaused").GetBoolean());
        Assert.False(body.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Owner_resumes_a_paused_restaurant_and_it_is_open_again()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        using var paused = await client.PostAsync(Url(restaurantId, "pause"), null);
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);

        using var response = await client.PostAsync(Url(restaurantId, "resume"), null);

        var body = await ReadOkJsonAsync(response);
        Assert.False(body.GetProperty("isPaused").GetBoolean());
        Assert.True(body.GetProperty("isOpen").GetBoolean());
        var details = await GetDetailsAsync(client, restaurantId);
        Assert.False(details.GetProperty("isPaused").GetBoolean());
        Assert.True(details.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Resuming_a_restaurant_that_is_not_paused_is_fine_twice()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var first = await client.PostAsync(Url(restaurantId, "resume"), null);
        using var second = await client.PostAsync(Url(restaurantId, "resume"), null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await ReadOkJsonAsync(second);
        Assert.False(body.GetProperty("isPaused").GetBoolean());
        Assert.True(body.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Pausing_an_unlisted_restaurant_never_lists_it_and_resuming_never_opens_it()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId, listed: false);
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        using var paused = await client.PostAsync(Url(restaurantId, "pause"), null);
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);

        using var response = await client.PostAsync(Url(restaurantId, "resume"), null);

        var body = await ReadOkJsonAsync(response);
        Assert.False(body.GetProperty("isListed").GetBoolean());
        Assert.False(body.GetProperty("isPaused").GetBoolean());
        Assert.False(body.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Pausing_never_touches_in_flight_orders_and_they_can_still_progress()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        var productId = await _factory.CreateProductAsync(restaurantId, "Test dish", 40m);
        var customerId = await _factory.CreateCustomerAsync();
        var placedAt = OwnerWebApplicationFactory.FixedUtcNow.AddMinutes(-30);
        var awaitingId = await _factory.PlaceOrderAsync(
            restaurantId, customerId, placedAt, OrderStage.AwaitingRestaurant, productId);
        var acceptedId = await _factory.PlaceOrderAsync(
            restaurantId, customerId, placedAt.AddMinutes(1), OrderStage.Accepted, productId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var paused = await client.PostAsync(Url(restaurantId, "pause"), null);

        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);
        Assert.Equal(OrderFulfillmentStatus.AwaitingRestaurant, await ReadFulfillmentStatusAsync(awaitingId));
        Assert.Equal(OrderFulfillmentStatus.Accepted, await ReadFulfillmentStatusAsync(acceptedId));
        using var board = await client.GetAsync($"/api/owner/restaurants/{restaurantId}/orders/active");
        var boardIds = (await ReadOkJsonAsync(board)).EnumerateArray().Select(o => o.GetProperty("id").GetInt32());
        Assert.Equal([awaitingId, acceptedId], boardIds);
        using var accept = await client.PostAsync($"/api/owner/orders/{awaitingId}/accept", null);
        using var startPreparing = await client.PostAsync($"/api/owner/orders/{acceptedId}/start-preparing", null);
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        Assert.Equal(HttpStatusCode.OK, startPreparing.StatusCode);
    }

    // ---- Opening hours ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_sets_opening_hours_that_cross_midnight_and_open_now_follows_them()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PutAsJsonAsync(Url(restaurantId, "opening-hours"), EveningHours);

        var body = await ReadOkJsonAsync(response);
        Assert.Equal("18:00:00", body.GetProperty("openingHours").GetProperty("opensAt").GetString());
        Assert.Equal("02:00:00", body.GetProperty("openingHours").GetProperty("closesAt").GetString());
        Assert.False(body.GetProperty("isOpen").GetBoolean());
        var details = await GetDetailsAsync(client, restaurantId);
        Assert.Equal("18:00:00", details.GetProperty("openingHours").GetProperty("opensAt").GetString());
        Assert.Equal("02:00:00", details.GetProperty("openingHours").GetProperty("closesAt").GetString());
        Assert.False(details.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task Owner_widens_the_opening_hours_of_a_closed_restaurant_and_it_opens()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(
            ownerId, opensAt: new TimeOnly(18, 0), closesAt: new TimeOnly(23, 0));
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PutAsJsonAsync(
            Url(restaurantId, "opening-hours"), new { opensAt = "11:00:00", closesAt = "23:00:00" });

        var body = await ReadOkJsonAsync(response);
        Assert.True(body.GetProperty("isOpen").GetBoolean());
        Assert.Equal("11:00:00", body.GetProperty("openingHours").GetProperty("opensAt").GetString());
    }

    [Fact]
    public async Task Opening_hours_whose_start_equals_the_end_are_refused_and_the_hours_are_kept()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PutAsJsonAsync(
            Url(restaurantId, "opening-hours"), new { opensAt = "10:00:00", closesAt = "10:00:00" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("InvalidOpeningHours", problem.GetProperty("errorCode").GetString());
        var details = await GetDetailsAsync(client, restaurantId);
        Assert.Equal("09:00:00", details.GetProperty("openingHours").GetProperty("opensAt").GetString());
        Assert.Equal("23:00:00", details.GetProperty("openingHours").GetProperty("closesAt").GetString());
    }

    [Theory]
    [InlineData("{\"closesAt\":\"22:00:00\"}")]
    [InlineData("{\"opensAt\":\"10:00:00\"}")]
    [InlineData("{}")]
    public async Task Opening_hours_without_both_times_are_a_400(string json)
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await client.PutAsync(
            Url(restaurantId, "opening-hours"),
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var details = await GetDetailsAsync(client, restaurantId);
        Assert.Equal("09:00:00", details.GetProperty("openingHours").GetProperty("opensAt").GetString());
    }

    [Fact]
    public async Task Updating_the_opening_hours_never_resumes_a_paused_restaurant()
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateAuthenticatedClient(ownerId);
        using var paused = await client.PostAsync(Url(restaurantId, "pause"), null);
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);

        using var response = await client.PutAsJsonAsync(
            Url(restaurantId, "opening-hours"), new { opensAt = "08:00:00", closesAt = "23:59:00" });

        var body = await ReadOkJsonAsync(response);
        Assert.True(body.GetProperty("isPaused").GetBoolean());
        Assert.False(body.GetProperty("isOpen").GetBoolean());
    }

    // ---- Ownership ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("opening-hours")]
    public async Task Command_on_another_owners_restaurant_and_on_a_missing_one_is_the_same_404(string action)
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var (otherOwnerId, foreignId) = await ArrangeRestaurantAsync();
        await ArrangeSoTheCommandWouldChangeAsync(action, foreignId);
        var before = await ReadRestaurantStateAsync(foreignId);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var foreign = await SendAsync(client, action, foreignId);
        using var missing = await SendAsync(client, action, int.MaxValue);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var foreignBody = await foreign.Content.ReadFromJsonAsync<JsonElement>();
        var missingBody = await missing.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RestaurantNotFound", foreignBody.GetProperty("errorCode").GetString());
        foreach (var member in new[] { "status", "title", "detail", "errorCode" })
        {
            Assert.Equal(missingBody.GetProperty(member).ToString(), foreignBody.GetProperty(member).ToString());
        }

        Assert.Equal(before, await ReadRestaurantStateAsync(foreignId));
        using var otherClient = _factory.CreateAuthenticatedClient(otherOwnerId);
        var untouched = await GetDetailsAsync(otherClient, foreignId);
        Assert.Equal(before.IsPaused, untouched.GetProperty("isPaused").GetBoolean());
        Assert.Equal("09:00:00", untouched.GetProperty("openingHours").GetProperty("opensAt").GetString());
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("opening-hours")]
    public async Task Command_on_an_unowned_seeded_restaurant_is_not_found(string action)
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        await ArrangeSoTheCommandWouldChangeAsync(action, 1);
        var before = await ReadRestaurantStateAsync(1);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await SendAsync(client, action, 1);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(before, await ReadRestaurantStateAsync(1));
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("opening-hours")]
    public async Task Command_without_a_token_is_unauthorized(string action)
    {
        var (_, restaurantId) = await ArrangeRestaurantAsync();
        using var client = _factory.CreateClient();

        using var response = await SendAsync(client, action, restaurantId);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("opening-hours")]
    public async Task Command_by_an_owner_whose_capability_was_revoked_is_forbidden(string action)
    {
        var (ownerId, restaurantId) = await ArrangeRestaurantAsync();
        await _factory.SetCapabilitiesAsync(ownerId, UserType.Customer);
        using var client = _factory.CreateAuthenticatedClient(ownerId);

        using var response = await SendAsync(client, action, restaurantId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- Helpers ----------------------------------------------------------------------------------------------

    private static string Url(int restaurantId, string action) => $"/api/owner/restaurants/{restaurantId}/{action}";

    /// <summary>Sends <paramref name="action"/> with a body that is valid for it, so only access or ownership can refuse.</summary>
    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string action, int restaurantId) =>
        action == "opening-hours"
            ? client.PutAsJsonAsync(Url(restaurantId, action), EveningHours)
            : client.PostAsync(Url(restaurantId, action), null);

    /// <summary>An owner with one listed restaurant open 09:00–23:00, so it is open at the fixed 12:00.</summary>
    private async Task<(int OwnerId, int RestaurantId)> ArrangeRestaurantAsync()
    {
        var ownerId = await _factory.CreateUserAsync(UserType.RestaurantOwner);
        var restaurantId = await _factory.CreateRestaurantAsync(ownerId);
        return (ownerId, restaurantId);
    }

    private static async Task<JsonElement> GetDetailsAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return await ReadOkJsonAsync(response);
    }

    private static Task<JsonElement> GetDetailsAsync(HttpClient client, int restaurantId) =>
        GetDetailsAsync(client, $"/api/owner/restaurants/{restaurantId}");

    private static async Task<JsonElement> ReadOkJsonAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {content}");
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    /// <summary>
    /// Puts the restaurant in the state <paramref name="action"/> would change (paused before a resume, not paused
    /// before a pause), so a refused command that still wrote something cannot hide behind a no-op.
    /// </summary>
    private async Task ArrangeSoTheCommandWouldChangeAsync(string action, int restaurantId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = await db.Restaurants.SingleAsync(r => r.Id == restaurantId);
        if (action == "resume") restaurant.Pause(); else restaurant.Resume();
        await db.SaveChangesAsync();
    }

    /// <summary>The stored settings and row version, read straight from the database (the owner cannot read it).</summary>
    private async Task<RestaurantState> ReadRestaurantStateAsync(int restaurantId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = await db.Restaurants.AsNoTracking().SingleAsync(r => r.Id == restaurantId);
        return new RestaurantState(
            restaurant.IsPaused,
            restaurant.OpeningHours.Start,
            restaurant.OpeningHours.End,
            Convert.ToBase64String(restaurant.RowVersion));
    }

    private sealed record RestaurantState(bool IsPaused, TimeOnly OpensAt, TimeOnly ClosesAt, string RowVersion);

    private async Task<OrderFulfillmentStatus> ReadFulfillmentStatusAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        return await db.OrderFulfillments.AsNoTracking()
            .Where(f => f.OrderId == orderId)
            .Select(f => f.Status)
            .SingleAsync();
    }
}
