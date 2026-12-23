using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Abstractions;
using Talabat.Customer.API.Tests.Infrastructure;
using Talabat.Domain.Aggregates.Catalog;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.Ordering;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.ValueObjects;
using Talabat.Infrastructure.Persistence;
using Talabat.Tests.Shared;
using Xunit;

namespace Talabat.Customer.API.Tests;

/// <summary>
/// Phase 6b B1, issue #92: what the Otlob Customer app needs from the Customer contract (frontend spec
/// <c>specs/008-otlob-first-version/design.md</c>, test catalogue 1 to 8; decisions D3, D4, D5, D10, D13, D15, D16).
/// Every field is additive: the facts were already stored on <c>Restaurant</c>, <c>OrderFulfillment</c> and
/// <c>Delivery</c>.
/// </summary>
public sealed class OtlobCustomerContractTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly DateTime BaseTime = DateTime.UtcNow.AddHours(-3) is var now
        ? new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Utc)
        : default;

    private readonly CustomWebApplicationFactory _factory;

    public OtlobCustomerContractTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // Test 1 (D3, D4): the restaurant list and the menu send opening and closing times.
    [Fact]
    public async Task Restaurant_list_and_menu_send_opening_and_closing_times()
    {
        var restaurantId = CreateRestaurant(new TimeOnly(10, 0), new TimeOnly(23, 30));
        using var client = _factory.CreateClient();

        var listed = await FindListedAsync(client, restaurantId);
        Assert.Equal("10:00:00", listed.GetProperty("opensAt").GetString());
        Assert.Equal("23:30:00", listed.GetProperty("closesAt").GetString());

        var menu = await GetJsonAsync(client, $"/api/catalog/restaurants/{restaurantId}/menu");
        Assert.Equal("10:00:00", menu.GetProperty("opensAt").GetString());
        Assert.Equal("23:30:00", menu.GetProperty("closesAt").GetString());
    }

    // Test 2 (D4): open, outside its Opening Hours, and Paused can be told apart in the list and in the menu.
    [Fact]
    public async Task Open_outside_hours_and_paused_restaurants_are_told_apart_in_list_and_menu()
    {
        var openId = CreateRestaurant(TimeOnly.MinValue, TimeOnly.MaxValue);
        var (opensAt, closesAt) = HoursThatExcludeNow();
        var outsideHoursId = CreateRestaurant(opensAt, closesAt);
        var pausedId = CreateRestaurant(TimeOnly.MinValue, TimeOnly.MaxValue);
        _factory.PauseRestaurant(pausedId);
        using var client = _factory.CreateClient();

        Assert.Equal("Open", (await FindListedAsync(client, openId)).GetProperty("openState").GetString());
        Assert.Equal(
            "OutsideOpeningHours",
            (await FindListedAsync(client, outsideHoursId)).GetProperty("openState").GetString());
        Assert.Equal("ClosedForNow", (await FindListedAsync(client, pausedId)).GetProperty("openState").GetString());

        var openMenu = await GetJsonAsync(client, $"/api/catalog/restaurants/{openId}/menu");
        Assert.Equal("Open", openMenu.GetProperty("openState").GetString());
        Assert.True(openMenu.GetProperty("isOpen").GetBoolean());

        var outsideHoursMenu = await GetJsonAsync(client, $"/api/catalog/restaurants/{outsideHoursId}/menu");
        Assert.Equal("OutsideOpeningHours", outsideHoursMenu.GetProperty("openState").GetString());
        Assert.False(outsideHoursMenu.GetProperty("isOpen").GetBoolean());

        var pausedMenu = await GetJsonAsync(client, $"/api/catalog/restaurants/{pausedId}/menu");
        Assert.Equal("ClosedForNow", pausedMenu.GetProperty("openState").GetString());
        Assert.False(pausedMenu.GetProperty("isOpen").GetBoolean());
    }

    // Test 3 (D4): a Paused restaurant outside its hours is still "closed for now", so no opening time is promised.
    [Fact]
    public async Task Paused_restaurant_outside_its_hours_is_closed_for_now()
    {
        var (opensAt, closesAt) = HoursThatExcludeNow();
        var restaurantId = CreateRestaurant(opensAt, closesAt);
        _factory.PauseRestaurant(restaurantId);
        using var client = _factory.CreateClient();

        var listed = await FindListedAsync(client, restaurantId);
        Assert.Equal("ClosedForNow", listed.GetProperty("openState").GetString());
        Assert.False(listed.GetProperty("isActive").GetBoolean());

        var menu = await GetJsonAsync(client, $"/api/catalog/restaurants/{restaurantId}/menu");
        Assert.Equal("ClosedForNow", menu.GetProperty("openState").GetString());
        Assert.False(menu.GetProperty("isOpen").GetBoolean());
    }

    // Test 2 (review of PR #96): an unlisted restaurant is no longer in the list, but its menu link still works; it
    // promises no opening time either, even inside its hours.
    [Fact]
    public async Task Unlisted_restaurant_menu_is_closed_for_now()
    {
        var restaurantId = CreateRestaurant(TimeOnly.MinValue, TimeOnly.MaxValue);
        _factory.UnlistRestaurant(restaurantId);
        using var client = _factory.CreateClient();

        var menu = await GetJsonAsync(client, $"/api/catalog/restaurants/{restaurantId}/menu");

        Assert.Equal("ClosedForNow", menu.GetProperty("openState").GetString());
        Assert.False(menu.GetProperty("isOpen").GetBoolean());
    }

    // Test 4 (D5, D10): the menu sends the restaurant's photo and description, and an empty photo as null.
    [Fact]
    public async Task Menu_sends_the_restaurant_photo_and_description_and_an_empty_photo_as_null()
    {
        var withPhotoId = CreateRestaurant(
            TimeOnly.MinValue,
            TimeOnly.MaxValue,
            imageUrl: "/images/catalog/restaurants/b1-photo.webp",
            description: "Charcoal, bread and patience.");
        var withoutPhotoId = CreateRestaurant(TimeOnly.MinValue, TimeOnly.MaxValue, imageUrl: null);
        using var client = _factory.CreateClient();

        var withPhoto = await GetJsonAsync(client, $"/api/catalog/restaurants/{withPhotoId}/menu");
        Assert.Equal(
            "https://customer.test/images/catalog/restaurants/b1-photo.webp",
            withPhoto.GetProperty("imageUrl").GetString());
        Assert.Equal("Charcoal, bread and patience.", withPhoto.GetProperty("description").GetString());

        var withoutPhoto = await GetJsonAsync(client, $"/api/catalog/restaurants/{withoutPhotoId}/menu");
        Assert.Equal(JsonValueKind.Null, withoutPhoto.GetProperty("imageUrl").ValueKind);
    }

    // Test 5 (boards 62, 63; D15): a just-placed order has no stage time yet.
    [Fact]
    public async Task Order_details_of_a_placed_order_send_no_stage_times()
    {
        var (customerId, orderId, _, _) = await SeedOrderAsync();
        using var client = CreateCustomerClient(customerId);

        var timeline = (await GetJsonAsync(client, $"/api/me/orders/{orderId}")).GetProperty("timeline");

        foreach (var stage in StageNames)
        {
            Assert.Equal(JsonValueKind.Null, timeline.GetProperty(stage).ValueKind);
        }
    }

    // Test 5: a delivered order sends the time of every stage it reached, as UTC, and no ending.
    [Fact]
    public async Task Order_details_send_the_time_of_each_stage_reached()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        var agentId = await CreateAgentAsync("Omar Hassan");
        await ChangeOrderAsync(orderId, agentId, o =>
        {
            var (fulfillment, service, agent) = (o.Fulfillment, o.Service, o.Agent!);
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            fulfillment.StartPreparing(restaurantId, At(2));
            service.Assign(delivery, agent, At(3));
            fulfillment.MarkReady(restaurantId, At(4));
            delivery.MarkArrivedAtRestaurant(agentId, At(5));
            delivery.MarkPickedUp(agentId, At(6));
            fulfillment.HandOver(restaurantId, At(6));
            delivery.MarkOutForDelivery(agentId, At(7));
            service.CompleteDelivery(delivery, agent, At(8));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var timeline = (await GetJsonAsync(client, $"/api/me/orders/{orderId}")).GetProperty("timeline");

        AssertTime(At(1), timeline, "acceptedAt");
        AssertTime(At(2), timeline, "preparingAt");
        AssertTime(At(4), timeline, "readyAt");
        AssertTime(At(6), timeline, "onTheWayAt");
        AssertTime(At(8), timeline, "deliveredAt");
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("endedAt").ValueKind);
        Assert.EndsWith("Z", timeline.GetProperty("acceptedAt").GetString());
    }

    // Test 5: a kitchen may skip Preparing; then Preparing has no time, and the later stages are still unreached.
    [Fact]
    public async Task Order_details_send_no_preparing_time_when_the_kitchen_skipped_it()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        await ChangeOrderAsync(orderId, agentId: null, o =>
        {
            var fulfillment = o.Fulfillment;
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            fulfillment.MarkReady(restaurantId, At(2));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var timeline = (await GetJsonAsync(client, $"/api/me/orders/{orderId}")).GetProperty("timeline");

        AssertTime(At(1), timeline, "acceptedAt");
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("preparingAt").ValueKind);
        AssertTime(At(2), timeline, "readyAt");
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("onTheWayAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("deliveredAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("endedAt").ValueKind);
    }

    // Test 5: an ending (here a restaurant rejection) has a time; the stages never reached have none.
    [Fact]
    public async Task Order_details_send_the_ending_time_of_a_rejected_order()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        await ChangeOrderAsync(orderId, agentId: null, o =>
        {
            o.Fulfillment.Reject(restaurantId, FulfillmentReasonCode.RestaurantBusy, null, At(1));
            return null;
        });
        using var client = CreateCustomerClient(customerId);

        var timeline = (await GetJsonAsync(client, $"/api/me/orders/{orderId}")).GetProperty("timeline");

        AssertTime(At(1), timeline, "endedAt");
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("acceptedAt").ValueKind);
    }

    // Test 5 (review of PR #96): a customer who cancels before acceptance ends the order with no stage reached.
    [Fact]
    public async Task Order_details_of_an_order_cancelled_before_acceptance_send_only_the_ending()
    {
        var (customerId, orderId, _, _) = await SeedOrderAsync();
        await ChangeOrderAsync(orderId, agentId: null, o =>
        {
            o.Fulfillment.CancelByCustomer(null, null, At(1));
            return null;
        });
        using var client = CreateCustomerClient(customerId);

        var details = await GetJsonAsync(client, $"/api/me/orders/{orderId}");
        var timeline = details.GetProperty("timeline");

        Assert.Equal("Cancelled", details.GetProperty("status").GetString());
        AssertTime(At(1), timeline, "endedAt");
        foreach (var stage in StageNames.Where(stage => stage != "endedAt"))
        {
            Assert.Equal(JsonValueKind.Null, timeline.GetProperty(stage).ValueKind);
        }
    }

    // Test 5: an order cancelled after acceptance keeps the stages it reached and adds its ending.
    [Fact]
    public async Task Order_details_keep_reached_stages_and_the_ending_of_a_cancelled_order()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        await ChangeOrderAsync(orderId, agentId: null, o =>
        {
            var fulfillment = o.Fulfillment;
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            fulfillment.StartPreparing(restaurantId, At(2));
            fulfillment.CancelByAdmin(FulfillmentReasonCode.RestaurantRequested, null, At(3));
            delivery.Cancel(At(3));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var details = await GetJsonAsync(client, $"/api/me/orders/{orderId}");
        var timeline = details.GetProperty("timeline");

        Assert.Equal("Cancelled", details.GetProperty("status").GetString());
        AssertTime(At(1), timeline, "acceptedAt");
        AssertTime(At(2), timeline, "preparingAt");
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("readyAt").ValueKind);
        AssertTime(At(3), timeline, "endedAt");
    }

    // Test 5: a failed delivery ends at the failure time, after the food was on the way.
    [Fact]
    public async Task Order_details_send_the_ending_time_of_a_failed_delivery()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        var agentId = await CreateAgentAsync("Karim Adel");
        await ChangeOrderAsync(orderId, agentId, o =>
        {
            var (fulfillment, service, agent) = (o.Fulfillment, o.Service, o.Agent!);
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            service.Assign(delivery, agent, At(2));
            fulfillment.MarkReady(restaurantId, At(3));
            delivery.MarkArrivedAtRestaurant(agentId, At(4));
            delivery.MarkPickedUp(agentId, At(5));
            fulfillment.HandOver(restaurantId, At(5));
            service.FailDelivery(delivery, agent, FulfillmentReasonCode.CustomerUnreachable, null, At(9));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var timeline = (await GetJsonAsync(client, $"/api/me/orders/{orderId}")).GetProperty("timeline");

        AssertTime(At(5), timeline, "onTheWayAt");
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("deliveredAt").ValueKind);
        AssertTime(At(9), timeline, "endedAt");
    }

    // Test 6 (D13): the agent's first name appears once assigned and disappears after a Release; nothing else of the
    // agent is sent.
    [Fact]
    public async Task Agent_first_name_appears_once_assigned_and_disappears_after_a_release()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        var agentId = await CreateAgentAsync("Omar Farouk Saleh", phoneNumber: "+201555000777");
        await ChangeOrderAsync(orderId, agentId: null, o =>
        {
            var fulfillment = o.Fulfillment;
            fulfillment.Accept(restaurantId, At(1));
            return o.CreateDelivery(At(1));
        });
        using var client = CreateCustomerClient(customerId);

        var unassigned = await GetJsonAsync(client, $"/api/me/orders/{orderId}");
        Assert.Equal(JsonValueKind.Null, unassigned.GetProperty("deliveryAgentFirstName").ValueKind);

        await ChangeOrderAsync(orderId, agentId, o =>
        {
            o.Service.Assign(o.Delivery!, o.Agent!, At(2));
            return o.Delivery;
        });

        var assignedJson = await GetStringAsync(client, $"/api/me/orders/{orderId}");
        using (var assigned = JsonDocument.Parse(assignedJson))
        {
            Assert.Equal("Omar", assigned.RootElement.GetProperty("deliveryAgentFirstName").GetString());
            Assert.True(assigned.RootElement.GetProperty("deliveryAgentAssigned").GetBoolean());
            var agentProperties = assigned.RootElement.EnumerateObject()
                .Select(property => property.Name)
                .Where(name => name.Contains("agent", StringComparison.OrdinalIgnoreCase))
                .Order()
                .ToArray();
            Assert.Equal(["deliveryAgentAssigned", "deliveryAgentFirstName"], agentProperties);
        }

        Assert.DoesNotContain("Farouk", assignedJson);
        Assert.DoesNotContain("Saleh", assignedJson);
        Assert.DoesNotContain("+201555000777", assignedJson);

        await ChangeOrderAsync(orderId, agentId, o =>
        {
            o.Service.ReleaseDelivery(o.Delivery!, o.Agent!, At(3));
            return o.Delivery;
        });

        var released = await GetJsonAsync(client, $"/api/me/orders/{orderId}");
        Assert.Equal(JsonValueKind.Null, released.GetProperty("deliveryAgentFirstName").ValueKind);
        Assert.False(released.GetProperty("deliveryAgentAssigned").GetBoolean());
    }

    // Test 6 (review of PR #96): an order cancelled after an agent claimed it names no agent. The cancelled delivery
    // keeps AssignedAgentId for the agent's history, but the customer sees deliveryAgentAssigned false, and the name
    // must agree with it.
    [Fact]
    public async Task Order_cancelled_after_an_agent_claimed_it_names_no_agent()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        var agentId = await CreateAgentAsync("Omar Farouk");
        await ChangeOrderAsync(orderId, agentId, o =>
        {
            var (fulfillment, service, agent) = (o.Fulfillment, o.Service, o.Agent!);
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            service.Assign(delivery, agent, At(2));
            fulfillment.CancelByAdmin(FulfillmentReasonCode.RestaurantRequested, null, At(3));
            service.CancelDelivery(delivery, agent, At(3));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var details = await GetJsonAsync(client, $"/api/me/orders/{orderId}");

        Assert.Equal("Cancelled", details.GetProperty("status").GetString());
        Assert.False(details.GetProperty("deliveryAgentAssigned").GetBoolean());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("deliveryAgentFirstName").ValueKind);
    }

    // Test 6 (board 63, "Omar brought it at 8:44"): the name stays once the order was delivered.
    [Fact]
    public async Task Delivered_order_still_names_its_agent()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        var agentId = await CreateAgentAsync("Omar Farouk");
        await ChangeOrderAsync(orderId, agentId, o =>
        {
            var (fulfillment, service, agent) = (o.Fulfillment, o.Service, o.Agent!);
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            service.Assign(delivery, agent, At(2));
            fulfillment.MarkReady(restaurantId, At(3));
            delivery.MarkArrivedAtRestaurant(agentId, At(4));
            delivery.MarkPickedUp(agentId, At(5));
            fulfillment.HandOver(restaurantId, At(5));
            delivery.MarkOutForDelivery(agentId, At(6));
            service.CompleteDelivery(delivery, agent, At(7));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var details = await GetJsonAsync(client, $"/api/me/orders/{orderId}");

        Assert.Equal("Delivered", details.GetProperty("status").GetString());
        Assert.Equal("Omar", details.GetProperty("deliveryAgentFirstName").GetString());
    }

    // Test 6: the name stays after a failed delivery too: the agent did have the food.
    [Fact]
    public async Task Failed_delivery_still_names_its_agent()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        var agentId = await CreateAgentAsync("Omar Farouk");
        await ChangeOrderAsync(orderId, agentId, o =>
        {
            var (fulfillment, service, agent) = (o.Fulfillment, o.Service, o.Agent!);
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            service.Assign(delivery, agent, At(2));
            fulfillment.MarkReady(restaurantId, At(3));
            delivery.MarkArrivedAtRestaurant(agentId, At(4));
            delivery.MarkPickedUp(agentId, At(5));
            fulfillment.HandOver(restaurantId, At(5));
            service.FailDelivery(delivery, agent, FulfillmentReasonCode.CustomerUnreachable, null, At(6));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var details = await GetJsonAsync(client, $"/api/me/orders/{orderId}");

        Assert.Equal("DeliveryFailed", details.GetProperty("status").GetString());
        Assert.Equal("Omar", details.GetProperty("deliveryAgentFirstName").GetString());
    }

    // Test 6: an agent whose full name is a single word is sent that word.
    [Fact]
    public async Task Agent_with_a_one_word_name_is_sent_that_name()
    {
        var (customerId, orderId, restaurantId, _) = await SeedOrderAsync();
        var agentId = await CreateAgentAsync("Mostafa");
        await ChangeOrderAsync(orderId, agentId, o =>
        {
            var (fulfillment, service, agent) = (o.Fulfillment, o.Service, o.Agent!);
            fulfillment.Accept(restaurantId, At(1));
            var delivery = o.CreateDelivery(At(1));
            service.Assign(delivery, agent, At(2));
            return delivery;
        });
        using var client = CreateCustomerClient(customerId);

        var details = await GetJsonAsync(client, $"/api/me/orders/{orderId}");

        Assert.Equal("Mostafa", details.GetProperty("deliveryAgentFirstName").GetString());
    }

    // Test 7 (D16): every order line sends its product id.
    [Fact]
    public async Task Every_order_line_sends_its_product_id()
    {
        var (customerId, orderId, _, productIds) = await SeedOrderAsync(productCount: 2);
        using var client = CreateCustomerClient(customerId);

        var details = await GetJsonAsync(client, $"/api/me/orders/{orderId}");

        var lines = details.GetProperty("items").EnumerateArray()
            .Select(item => (Name: item.GetProperty("productName").GetString(), Id: item.GetProperty("productId").GetInt32()))
            .OrderBy(line => line.Id)
            .ToArray();
        Assert.Equal(productIds.Order().ToArray(), lines.Select(line => line.Id).ToArray());
        Assert.Equal(["B1 Dish 1", "B1 Dish 2"], lines.Select(line => line.Name).ToArray());
    }

    // Test 8: the change is only additive. Every property the committed contract had before B1 keeps its schema, and
    // stays required; the new ones are there. (The parity test compares the whole committed contract.)
    [Theory]
    [MemberData(nameof(PreviousSchemas))]
    public async Task Existing_contract_fields_are_unchanged(string schemaName, string previousSchemaJson)
    {
        using var client = _factory.CreateClient();
        using var runtime = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        using var previous = JsonDocument.Parse(previousSchemaJson);
        var schema = runtime.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);
        var required = schema.GetProperty("required").EnumerateArray().Select(item => item.GetString()).ToHashSet();

        foreach (var property in previous.RootElement.GetProperty("properties").EnumerateObject())
        {
            Assert.True(
                schema.GetProperty("properties").TryGetProperty(property.Name, out var current),
                $"{schemaName}.{property.Name} is gone.");
            Assert.Empty(OpenApiContract.FindDifferences(property.Value, current));
            Assert.Contains(property.Name, required);
        }
    }

    [Theory]
    [InlineData("RestaurantSummaryDto", "opensAt", "closesAt", "openState")]
    [InlineData("MenuResponse", "opensAt", "closesAt", "openState", "isOpen", "imageUrl", "description")]
    [InlineData("OrderDetailResponse", "timeline", "deliveryAgentFirstName")]
    [InlineData("OrderTimelineDto", "acceptedAt", "preparingAt", "readyAt", "onTheWayAt", "deliveredAt", "endedAt")]
    [InlineData("OrderLineItemDto", "productId")]
    public async Task New_contract_fields_are_present(string schemaName, params string[] newProperties)
    {
        using var client = _factory.CreateClient();
        using var runtime = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var schemas = runtime.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.True(schemas.TryGetProperty(schemaName, out var schema), $"{schemaName} is missing.");
        foreach (var property in newProperties)
        {
            Assert.True(schema.GetProperty("properties").TryGetProperty(property, out _), $"{schemaName}.{property} is missing.");
        }
    }

    [Fact]
    public async Task Restaurant_open_state_is_a_string_enum_of_three_values()
    {
        using var client = _factory.CreateClient();
        using var runtime = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        var values = runtime.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("RestaurantOpenState").GetProperty("enum").EnumerateArray()
            .Select(value => value.GetString())
            .ToArray();

        Assert.Equal(["Open", "OutsideOpeningHours", "ClosedForNow"], values);
    }

    // The schemas as they were in the committed contract before B1 (main at 50dec0d).
    public static TheoryData<string, string> PreviousSchemas => new()
    {
        {
            "RestaurantSummaryDto",
            """{"properties":{"id":{"pattern":"^-?(?:0|[1-9]\\d*)$","type":"integer","format":"int32"},"name":{"type":"string"},"description":{"type":"string"},"imageUrl":{"type":"string","nullable":true},"isActive":{"type":"boolean"}}}"""
        },
        {
            "MenuResponse",
            """{"properties":{"restaurantId":{"pattern":"^-?(?:0|[1-9]\\d*)$","type":"integer","format":"int32"},"restaurantName":{"type":"string"},"products":{"type":"array","items":{"$ref":"#/components/schemas/MenuProductDto"}}}}"""
        },
        {
            "OrderDetailResponse",
            """{"properties":{"id":{"pattern":"^-?(?:0|[1-9]\\d*)$","type":"integer","format":"int32"},"customerId":{"pattern":"^-?(?:0|[1-9]\\d*)$","type":"integer","format":"int32"},"restaurantId":{"pattern":"^-?(?:0|[1-9]\\d*)$","type":"integer","format":"int32"},"restaurantName":{"type":"string"},"deliveryAddress":{"$ref":"#/components/schemas/OrderDeliveryAddressDto"},"items":{"type":"array","items":{"$ref":"#/components/schemas/OrderLineItemDto"}},"total":{"$ref":"#/components/schemas/MoneyDto"},"placedAt":{"type":"string","format":"date-time"},"status":{"$ref":"#/components/schemas/CustomerOrderStatus"},"deliveryAgentAssigned":{"type":"boolean"},"cancelledBy":{"oneOf":[{"$ref":"#/components/schemas/CancellationActor"}],"nullable":true},"reasonCode":{"oneOf":[{"$ref":"#/components/schemas/FulfillmentReasonCode"}],"nullable":true}}}"""
        },
        {
            "OrderLineItemDto",
            """{"properties":{"productName":{"type":"string"},"unitPrice":{"$ref":"#/components/schemas/MoneyDto"},"quantity":{"pattern":"^-?(?:0|[1-9]\\d*)$","type":"integer","format":"int32"},"lineTotal":{"$ref":"#/components/schemas/MoneyDto"}}}"""
        }
    };

    private static readonly string[] StageNames =
        ["acceptedAt", "preparingAt", "readyAt", "onTheWayAt", "deliveredAt", "endedAt"];

    private static DateTime At(int minutes) => BaseTime.AddMinutes(minutes);

    private static void AssertTime(DateTime expected, JsonElement timeline, string stage)
    {
        var value = timeline.GetProperty(stage);
        Assert.True(value.ValueKind == JsonValueKind.String, $"{stage} has no time.");
        Assert.Equal(expected, value.GetDateTime().ToUniversalTime());
    }

    /// <summary>What a test arrangement may move through its domain transitions: one order's aggregates.</summary>
    private sealed record OrderArrangement(
        Order Order,
        OrderFulfillment Fulfillment,
        Delivery? Delivery,
        User? Agent,
        DeliveryAssignmentDomainService Service)
    {
        /// <summary>The delivery acceptance creates (design: acceptance creates the delivery, BR-DEL-016).</summary>
        public Delivery CreateDelivery(DateTime createdAt) =>
            new(
                Order.Id,
                Order.CustomerId,
                Order.RestaurantId,
                Order.RestaurantName,
                new DeliveryAddressSnapshot("7 Pickup Street", "Cairo", "7"),
                new DeliveryAddressSnapshot("1 B1 Street", "Cairo", "1"),
                createdAt);
    }

    /// <summary>
    /// Loads the order's fulfillment and delivery (and the agent, when given) in one scope, lets the test move them
    /// through their domain transitions, and saves. A delivery the arrangement creates is added.
    /// </summary>
    private async Task ChangeOrderAsync(int orderId, int? agentId, Func<OrderArrangement, Delivery?> change)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var order = await db.Orders.SingleAsync(item => item.Id == orderId);
        var fulfillment = await db.OrderFulfillments.SingleAsync(item => item.OrderId == orderId);
        var delivery = await db.Set<Delivery>().SingleOrDefaultAsync(item => item.OrderId == orderId);
        var agent = agentId is null ? null : await db.Users.SingleAsync(user => user.Id == agentId);

        var result = change(new OrderArrangement(order, fulfillment, delivery, agent, new DeliveryAssignmentDomainService()));
        if (delivery is null && result is not null)
        {
            db.Add(result);
        }

        await db.SaveChangesAsync();
    }

    private async Task<int> CreateAgentAsync(string fullName, string? phoneNumber = null)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var suffix = Guid.NewGuid().ToString("N");
        var agent = User.Register($"agent-{suffix}", $"agent-{suffix}@test.com", fullName);
        agent.SetPhoneNumber(phoneNumber);
        agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
        agent.ApproveDeliveryAgentApplication();
        agent.GoOnline();
        var result = await userManager.CreateAsync(agent, "Password1!");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Code)));
        return agent.Id;
    }

    /// <summary>A fresh customer with one placed order (fulfillment awaiting the restaurant) at a fresh restaurant.</summary>
    private async Task<(int CustomerId, int OrderId, int RestaurantId, int[] ProductIds)> SeedOrderAsync(int productCount = 1)
    {
        var (customerId, _) = _factory.CreateCustomerWithAddress();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();

        var restaurant = new Restaurant(
            $"B1 Kitchen {Guid.NewGuid():N}",
            "B1 order fixture",
            null,
            new TimeRange(TimeOnly.MinValue, TimeOnly.MaxValue),
            new Address("7 Pickup Street", "Cairo", "7"));
        db.Restaurants.Add(restaurant);
        await db.SaveChangesAsync();

        var products = Enumerable.Range(1, productCount)
            .Select(index => restaurant.AddProduct($"B1 Dish {index}", "B1 dish", new Money(10m * index), null))
            .ToList();
        await db.SaveChangesAsync();

        var order = Order.CreateFromCheckout(
            customerId,
            restaurant.Id,
            restaurantName: restaurant.Name,
            products.Select(product => new CheckoutItemSnapshot(product.Id, product.Name, product.CurrentPrice, 1)).ToList(),
            new DeliveryAddressSnapshot("1 B1 Street", "Cairo", "1"),
            BaseTime);
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        db.OrderFulfillments.Add(new OrderFulfillment(order.Id, restaurant.Id, BaseTime, TimeSpan.FromMinutes(10)));
        await db.SaveChangesAsync();

        return (customerId, order.Id, restaurant.Id, products.Select(product => product.Id).ToArray());
    }

    private int CreateRestaurant(
        TimeOnly opensAt,
        TimeOnly closesAt,
        string? imageUrl = null,
        string description = "B1 restaurant fixture")
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var restaurant = new Restaurant(
            $"B1 Restaurant {Guid.NewGuid():N}",
            description,
            imageUrl,
            new TimeRange(opensAt, closesAt),
            new Address("7 Pickup Street", "Cairo", "7"));
        db.Restaurants.Add(restaurant);
        db.SaveChanges();
        return restaurant.Id;
    }

    /// <summary>Opening Hours that start two hours after the restaurants' local time now, for four hours.</summary>
    private (TimeOnly OpensAt, TimeOnly ClosesAt) HoursThatExcludeNow()
    {
        using var scope = _factory.Services.CreateScope();
        var localTime = scope.ServiceProvider.GetRequiredService<IRestaurantLocalTimeProvider>();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var now = localTime.GetLocalTime(db.Restaurants.AsNoTracking().First(), DateTime.UtcNow);
        var opensAt = new TimeOnly(now.Hour, 0).AddHours(2);
        return (opensAt, opensAt.AddHours(4));
    }

    private HttpClient CreateCustomerClient(int customerId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, customerId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "Customer");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, "customer.api");
        return client;
    }

    private static async Task<string> GetStringAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url} returned {(int)response.StatusCode}: {body}");
        return body;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using var document = JsonDocument.Parse(await GetStringAsync(client, url));
        return document.RootElement.Clone();
    }

    private static async Task<JsonElement> FindListedAsync(HttpClient client, int restaurantId)
    {
        for (var page = 1; ; page++)
        {
            var root = await GetJsonAsync(client, $"/api/catalog/restaurants?page={page}&pageSize=50");
            var items = root.GetProperty("items").EnumerateArray().ToList();
            var match = items.SingleOrDefault(item => item.GetProperty("id").GetInt32() == restaurantId);
            if (match.ValueKind != JsonValueKind.Undefined)
            {
                return match;
            }

            Assert.True(items.Count == 50, $"Restaurant {restaurantId} is not listed.");
        }
    }
}
