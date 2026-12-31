using Talabat.Domain.DomainServices.StuckOrders;

namespace Talabat.Application.AdminOrders;

/// <summary>One row of the list of Stuck Orders: the order's row and why it needs a person.</summary>
/// <param name="WaitingSince">When the step the order is waiting at started.</param>
/// <param name="ProblemBeganAt">The moment the order became stuck.</param>
/// <param name="HandledBy">The Admin who is Handling the order; null when nobody is.</param>
public sealed record StuckOrderSummary(
    AdminOrderSummary Order,
    StuckOrderProblem Problem,
    DateTime WaitingSince,
    DateTime ProblemBeganAt,
    HandlingAdmin? HandledBy);

/// <summary>The Admin who is Handling a Stuck Order.</summary>
public sealed record HandlingAdmin(int Id, string FullName);
