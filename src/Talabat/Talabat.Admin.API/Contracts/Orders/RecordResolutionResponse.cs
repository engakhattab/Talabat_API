using Talabat.Domain.Aggregates.DeliveryManagement;

namespace Talabat.Admin.API.Contracts.Orders;

public sealed record RecordResolutionResponse(
    int OrderId,
    int DeliveryId,
    ResolutionOutcome Outcome,
    string? Note,
    DateTime ResolvedAt);
