using Talabat.Application.Common.Results;
using Talabat.Application.RestaurantOwners.Queries;

namespace Talabat.Application.RestaurantOwners.GetOwnedOrder;

/// <summary>
/// One order of any of the caller's restaurants (spec 013, user stories 19–20). An order of a restaurant they do not
/// own and a missing order give the same <see cref="ApplicationErrorCodes.OrderNotFound"/>, so order ids cannot be
/// enumerated.
/// </summary>
public sealed class GetOwnedOrderHandler
{
    private readonly IRestaurantOwnerQueries _queries;

    public GetOwnedOrderHandler(IRestaurantOwnerQueries queries)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    public async Task<UseCaseResult<OwnerOrder>> Handle(
        GetOwnedOrderQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var order = query.OrderId > 0
            ? await _queries.GetOwnedOrderAsync(query.OwnerId, query.OrderId, cancellationToken)
            : null;

        return order is null
            ? UseCaseResult<OwnerOrder>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.OrderNotFound, "Order was not found."))
            : UseCaseResult<OwnerOrder>.Success(order);
    }
}
