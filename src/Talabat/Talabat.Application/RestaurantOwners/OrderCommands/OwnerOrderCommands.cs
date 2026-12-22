using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.RestaurantOwners.OrderCommands;

// The owner's order commands (spec 013, user stories 23-27). OwnerId is the calling Restaurant Owner: the token's
// subject, never a route value. The restaurant they act as is derived from the order, after the ownership check.

public sealed record OwnerAcceptOrderCommand(int OwnerId, int OrderId);

public sealed record OwnerRejectOrderCommand(int OwnerId, int OrderId, FulfillmentReasonCode? ReasonCode, string? Note);

public sealed record OwnerStartPreparingCommand(int OwnerId, int OrderId);

public sealed record OwnerMarkReadyCommand(int OwnerId, int OrderId);

public sealed record OwnerCancelOrderCommand(int OwnerId, int OrderId, FulfillmentReasonCode? ReasonCode, string? Note);
