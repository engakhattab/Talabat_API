using Talabat.Application.Common.Results;
using Talabat.Application.Fulfillment;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.OrderCommands;

/// <summary>
/// The ownership check every owner order command starts with (spec 013 "Fulfillment commands", Q11): the order must
/// belong to a restaurant the caller owns, and the command then runs as that restaurant. A missing order and another
/// owner's order give the same <see cref="ApplicationErrorCodes.OrderNotFound"/>, so order ids cannot be enumerated.
/// </summary>
public sealed class OwnedOrderScope
{
    private readonly IRestaurantOwnerQueries _queries;

    public OwnedOrderScope(IRestaurantOwnerQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    /// <summary>
    /// Runs <paramref name="command"/> as the order's restaurant when <paramref name="ownerId"/> owns it; otherwise
    /// returns not found without running it.
    /// </summary>
    public async Task<UseCaseResult<T>> RunAsRestaurantAsync<T>(
        int ownerId,
        int orderId,
        Func<FulfillmentActor.Restaurant, Task<UseCaseResult<T>>> command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var restaurantId = orderId > 0
            ? await _queries.GetOwnedOrderRestaurantIdAsync(ownerId, orderId, cancellationToken)
            : null;

        return restaurantId is { } owned
            ? await command(new FulfillmentActor.Restaurant(owned))
            : UseCaseResult<T>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.OrderNotFound, "Order was not found."));
    }
}
