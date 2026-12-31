using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.AdminOrders;

/// <param name="TakeOverFromId">
/// The Admin to take the order over from. Null to take an order that nobody else is Handling.
/// </param>
public sealed record TakeHandlingCommand(int OrderId, int AdminId, int? TakeOverFromId);

public sealed record TakenHandling(int OrderId, DateTime TakenAt);

/// <summary>
/// An Admin starts Handling a Stuck Order. Nothing about it is stored but the Record's entry, which is a step on the
/// order like any other (ADR-0003). Handling is a sign for the other Admins and stops none of their actions.
/// </summary>
public sealed class TakeHandlingHandler
{
    private readonly IOrderRepository _orders;
    private readonly IAdminOrderQueries _queries;
    private readonly IRecordEntryRepository _records;
    private readonly IClock _clock;
    private readonly IUnitOfWork _unitOfWork;

    public TakeHandlingHandler(
        IOrderRepository orders,
        IAdminOrderQueries queries,
        IRecordEntryRepository records,
        IClock clock,
        IUnitOfWork unitOfWork)
    {
        _orders = orders ?? throw new ArgumentNullException(nameof(orders));
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        _records = records ?? throw new ArgumentNullException(nameof(records));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    public async Task<UseCaseResult<TakenHandling>> Handle(
        TakeHandlingCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        UseCaseResult<TakenHandling>? result = null;
        await _unitOfWork.ExecuteInTransactionAsync(
            async token => result = await TakeAsync(command, token), cancellationToken);
        return result!;
    }

    private async Task<UseCaseResult<TakenHandling>> TakeAsync(
        TakeHandlingCommand command,
        CancellationToken cancellationToken)
    {
        // Another take of this order waits here, so it reads what this one has written.
        if (!await _orders.LockAsync(command.OrderId, cancellationToken))
        {
            return UseCaseResult<TakenHandling>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.OrderNotFound, "Order was not found."));
        }

        var stuck = await _queries.FindStuckAsync(command.OrderId, cancellationToken);
        if (stuck is null)
        {
            return UseCaseResult<TakenHandling>.Failure(DomainExceptionMapper.Conflict(
                ApplicationErrorCodes.OrderNotStuck, "Order is not stuck, so there is nothing to handle."));
        }

        var handledBy = stuck.HandledBy;
        if (handledBy is not null && !handledBy.CanBeTakenBy(command.AdminId, command.TakeOverFromId))
        {
            return UseCaseResult<TakenHandling>.Failure(DomainExceptionMapper.Conflict(
                ApplicationErrorCodes.OrderAlreadyHandled, $"{handledBy.FullName} is already handling this order."));
        }

        var takenFrom = handledBy?.Id == command.AdminId ? null : handledBy;
        var now = _clock.UtcNow;
        await _records.AddAsync(
            RecordEntry.ByAdmin(
                command.AdminId,
                takenFrom is null ? RecordAction.HandlingTaken : RecordAction.HandlingTakenOver,
                now,
                new RecordSubject(command.OrderId, RestaurantId: stuck.Order.RestaurantId, PersonId: takenFrom?.Id)),
            cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return UseCaseResult<TakenHandling>.Success(new TakenHandling(command.OrderId, now));
    }
}
