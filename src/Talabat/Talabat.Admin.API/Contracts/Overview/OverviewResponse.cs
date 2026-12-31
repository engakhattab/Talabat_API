using Talabat.Application.AdminOverview;

namespace Talabat.Admin.API.Contracts.Overview;

/// <summary>Tonight's counts.</summary>
public sealed record OverviewResponse(
    OrdersMovingResponse OrdersMoving,
    AgentCountsResponse Agents,
    int ApplicantsWaiting)
{
    public static OverviewResponse From(TonightsCounts counts) =>
        new(
            OrdersMovingResponse.From(counts.OrdersMoving),
            new AgentCountsResponse(counts.Agents.Free, counts.Agents.OnTheRoad),
            counts.ApplicantsWaiting);
}

/// <summary>The orders that have not ended, by the status the customer sees.</summary>
public sealed record OrdersMovingResponse(int Placed, int Accepted, int Preparing, int ReadyForPickup, int OnTheWay)
{
    public static OrdersMovingResponse From(OrdersMovingCounts orders) =>
        new(orders.Placed, orders.Accepted, orders.Preparing, orders.ReadyForPickup, orders.OnTheWay);
}

/// <summary>
/// <c>free</c>: Available and seen in the last 15 minutes. <c>onTheRoad</c>: Busy with a delivery.
/// </summary>
public sealed record AgentCountsResponse(int Free, int OnTheRoad);
