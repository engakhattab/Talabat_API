namespace Talabat.Admin.API.Tests.Infrastructure;

/// <summary>One order of <see cref="EveryStage"/> and the facts its row must show.</summary>
public sealed record StagedOrder(int Id, int RestaurantId, DateTime PlacedAt, int? AgentId, string? AgentName);

/// <summary>
/// A database holding one order in every fulfillment and delivery pair the lifecycle can reach (17), each moved there
/// by the real use cases. The orders are created in the order of the fields below and placed a minute apart from
/// 10:01, except that <c>Rejected</c> and <c>CancelledEarly</c> are placed at the same moment, and <c>Placed</c>,
/// created last, is the oldest (10:00).
/// </summary>
public sealed class EveryStage : IAsyncLifetime
{
    private static readonly DateTime Morning = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    private DateTime _lastStep = Morning.AddHours(1);

    public AdminWebApplicationFactory Factory { get; } = new();

    public int AdminId { get; private set; }

    /// <summary>Claimed <c>AcceptedWaiting</c>, released it, then claimed <c>AcceptedClaimed</c>.</summary>
    public int ReleasingAgentId { get; private set; }

    /// <summary>By the pair's name, for example <c>ReadyClaimed</c>.</summary>
    public Dictionary<string, StagedOrder> Orders { get; } = [];

    public async Task InitializeAsync()
    {
        using var starter = Factory.CreateClient();
        AdminId = Factory.AdminUserId;
        using var admin = Factory.CreateClientFor(AdminId);
        ReleasingAgentId = await Factory.CreateAvailableAgentAsync("Rami Releaser");

        var id = await PlaceAsync(minute: 1);
        await AcceptAsync(admin, id);
        await StepAsync(() => Factory.ClaimAsync(id, ReleasingAgentId));
        await StepAsync(() => Factory.ReleaseAsync(id, ReleasingAgentId));
        Keep("AcceptedWaiting", id, minute: 1);

        id = await PlaceAsync(minute: 2);
        await AcceptAsync(admin, id);
        await StepAsync(() => Factory.ClaimAsync(id, ReleasingAgentId));
        Keep("AcceptedClaimed", id, minute: 2, ReleasingAgentId, "Rami Releaser");

        await ArrangeAsync(admin, "AcceptedArrived", minute: 3, claim: true, arrive: true);
        await ArrangeAsync(admin, "PreparingWaiting", minute: 4, prepare: true);
        await ArrangeAsync(admin, "PreparingClaimed", minute: 5, prepare: true, claim: true);
        await ArrangeAsync(admin, "PreparingArrived", minute: 6, prepare: true, claim: true, arrive: true);
        await ArrangeAsync(admin, "ReadyWaiting", minute: 7, ready: true);
        await ArrangeAsync(admin, "ReadyClaimed", minute: 8, restaurantId: 2, ready: true, claim: true);
        await ArrangeAsync(admin, "ReadyArrived", minute: 9, ready: true, claim: true, arrive: true);
        await ArrangeAsync(admin, "PickedUp", minute: 10, ready: true, claim: true, arrive: true, pickUp: true);

        var (order, agent) = await ArrangeAsync(
            admin, "OutForDelivery", minute: 11, ready: true, claim: true, arrive: true, pickUp: true);
        await StepAsync(() => Factory.GoOutForDeliveryAsync(order, agent));

        (order, agent) = await ArrangeAsync(
            admin, "Delivered", minute: 12, restaurantId: 2, ready: true, claim: true, arrive: true, pickUp: true);
        await StepAsync(() => Factory.GoOutForDeliveryAsync(order, agent));
        await StepAsync(() => Factory.DeliverAsync(order, agent));

        (order, agent) = await ArrangeAsync(
            admin, "Failed", minute: 13, ready: true, claim: true, arrive: true, pickUp: true, sameAgentAs: "Delivered");
        await StepAsync(() => Factory.FailAsync(order, agent));

        id = await PlaceAsync(minute: 14, restaurantId: 2);
        await StepAsync(() => admin.AssertOkAsync($"/api/orders/{id}/reject", new { reasonCode = "RestaurantBusy" }));
        Keep("Rejected", id, minute: 14, restaurantId: 2);

        id = await PlaceAsync(minute: 14);
        await StepAsync(() => Factory.CancelAsCustomerAsync(Factory.NonAdminUserId, id));
        Keep("CancelledEarly", id, minute: 14);

        (order, _) = await ArrangeAsync(admin, "CancelledAfterAccept", minute: 15, claim: true);
        await StepAsync(() => admin.AssertOkAsync(
            $"/api/orders/{order}/cancel", new { reasonCode = "CustomerRequested" }));

        id = await PlaceAsync(minute: 0, restaurantId: 2);
        Keep("Placed", id, minute: 0, restaurantId: 2);
    }

    public async Task DisposeAsync() => await Factory.DisposeAsync();

    private async Task<(int OrderId, int AgentId)> ArrangeAsync(
        HttpClient admin,
        string name,
        int minute,
        int restaurantId = 1,
        bool prepare = false,
        bool ready = false,
        bool claim = false,
        bool arrive = false,
        bool pickUp = false,
        string? sameAgentAs = null)
    {
        var id = await PlaceAsync(minute, restaurantId);
        await AcceptAsync(admin, id);
        if (prepare || ready)
        {
            await StepAsync(() => admin.AssertOkAsync($"/api/orders/{id}/start-preparing"));
        }

        if (ready)
        {
            await StepAsync(() => admin.AssertOkAsync($"/api/orders/{id}/mark-ready"));
        }

        if (!claim)
        {
            Keep(name, id, minute, restaurantId: restaurantId);
            return (id, 0);
        }

        var agentName = $"Agent {sameAgentAs ?? name}";
        var agentId = sameAgentAs is null
            ? await Factory.CreateAvailableAgentAsync(agentName)
            : Orders[sameAgentAs].AgentId!.Value;
        await StepAsync(() => Factory.ClaimAsync(id, agentId));
        if (arrive)
        {
            await StepAsync(() => Factory.ArriveAsync(id, agentId));
        }

        if (pickUp)
        {
            await StepAsync(() => Factory.PickUpAsync(id, agentId));
        }

        Keep(name, id, minute, agentId, agentName, restaurantId);
        return (id, agentId);
    }

    private Task<int> PlaceAsync(int minute, int restaurantId = 1)
    {
        Factory.Clock.Set(Morning.AddMinutes(minute));
        return Factory.PlaceOrderAsync(restaurantId);
    }

    private Task AcceptAsync(HttpClient admin, int orderId) =>
        StepAsync(() => admin.AssertOkAsync($"/api/orders/{orderId}/accept"));

    // Every step happens at its own minute, after the last order was placed.
    private Task StepAsync(Func<Task> step)
    {
        _lastStep = _lastStep.AddMinutes(1);
        Factory.Clock.Set(_lastStep);
        return step();
    }

    private void Keep(
        string name, int id, int minute, int? agentId = null, string? agentName = null, int restaurantId = 1) =>
        Orders.Add(name, new StagedOrder(id, restaurantId, Morning.AddMinutes(minute), agentId, agentName));
}
