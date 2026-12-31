using Talabat.Domain.DomainServices.StuckOrders;

namespace Talabat.Application.AdminOrders;

/// <summary>One row of the list of Stuck Orders: the order's row and why it needs a person.</summary>
/// <param name="WaitingSince">When the step the order is waiting at started.</param>
/// <param name="ProblemBeganAt">The moment the order became stuck.</param>
public sealed record StuckOrderSummary(
    AdminOrderSummary Order,
    StuckOrderProblem Problem,
    DateTime WaitingSince,
    DateTime ProblemBeganAt);
