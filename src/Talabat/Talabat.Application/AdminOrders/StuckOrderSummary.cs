using Talabat.Domain.DomainServices.StuckOrders;

namespace Talabat.Application.AdminOrders;

/// <summary>One row of the list of Stuck Orders: the order's row and why it needs a person.</summary>
/// <param name="ProblemBeganAt">The moment the order became stuck.</param>
public sealed record StuckOrderSummary(AdminOrderSummary Order, StuckOrderProblem Problem, DateTime ProblemBeganAt);
