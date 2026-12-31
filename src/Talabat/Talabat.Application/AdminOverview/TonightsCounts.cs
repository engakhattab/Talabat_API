namespace Talabat.Application.AdminOverview;

/// <summary>Tonight's counts, as an Admin reads them (spec 014, "Stuck Orders and Handling").</summary>
public sealed record TonightsCounts(OrdersMovingCounts OrdersMoving, AgentCounts Agents, int ApplicantsWaiting);

/// <summary>
/// The orders that have not ended, by the status the customer sees. A Stuck Order that has not ended is counted; one
/// whose delivery failed has ended.
/// </summary>
public sealed record OrdersMovingCounts(int Placed, int Accepted, int Preparing, int ReadyForPickup, int OnTheWay);

/// <summary>The Delivery Agents who could take an order now, and those who have one.</summary>
public sealed record AgentCounts(int Free, int OnTheRoad);
