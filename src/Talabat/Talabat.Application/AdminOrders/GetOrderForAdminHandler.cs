using Talabat.Application.Common.Results;
using Talabat.Application.RecordEntries;

namespace Talabat.Application.AdminOrders;

/// <summary>One order and its Record entries, newest first.</summary>
public sealed record AdminOrderWithRecord(AdminOrderDetails Order, IReadOnlyList<RecordEntryDto> RecordEntries);

/// <summary>One order, for an Admin.</summary>
public sealed class GetOrderForAdminHandler
{
    private readonly IAdminOrderQueries _orders;
    private readonly IRecordQueries _record;

    public GetOrderForAdminHandler(IAdminOrderQueries orders, IRecordQueries record)
    {
        _orders = orders ?? throw new ArgumentNullException(nameof(orders));
        _record = record ?? throw new ArgumentNullException(nameof(record));
    }

    public async Task<UseCaseResult<AdminOrderWithRecord>> Handle(
        int orderId,
        CancellationToken cancellationToken = default)
    {
        var order = orderId > 0 ? await _orders.GetAsync(orderId, cancellationToken) : null;

        if (order is null)
        {
            return UseCaseResult<AdminOrderWithRecord>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.OrderNotFound, "Order was not found."));
        }

        var entries = await _record.GetForOrderAsync(orderId, cancellationToken);
        return UseCaseResult<AdminOrderWithRecord>.Success(new AdminOrderWithRecord(order, entries));
    }
}
