namespace Talabat.Application.RestaurantOwners.CatalogCommands;

// The owner's product commands (spec 013 Q6, Q14, user stories 45-51). OwnerId is the calling Restaurant Owner: the
// token's subject, never a route value.

public sealed record AddProductCommand(int OwnerId, int RestaurantId, string Name, string Description, decimal Price);

public sealed record UpdateProductCommand(
    int OwnerId, int RestaurantId, int ProductId, string Name, string Description, decimal Price);

public sealed record SetProductAvailabilityCommand(int OwnerId, int RestaurantId, int ProductId, bool IsAvailable);

public sealed record RemoveProductCommand(int OwnerId, int RestaurantId, int ProductId);
