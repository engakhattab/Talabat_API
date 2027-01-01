using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Exceptions;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.AdminOrders;

public sealed record ResolveDeliveryCommand(int OrderId, int AdminId, ResolutionOutcome Outcome, string? Note);

public sealed record ResolvedDelivery(
    int DeliveryId,
    int OrderId,
    ResolutionOutcome Outcome,
    string? Note,
    DateTime ResolvedAt);

/// <summary>
/// An Admin records how a delivery failure was settled (spec 014 "Acting for others"). It changes no agent: the failure
/// already freed them.
/// </summary>
public sealed class ResolveDeliveryHandler
{
    private readonly IDeliveryRepository _deliveryRepository;
    private readonly IRecordEntryRepository _records;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public ResolveDeliveryHandler(
        IDeliveryRepository deliveryRepository,
        IRecordEntryRepository records,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _deliveryRepository = deliveryRepository ?? throw new ArgumentNullException(nameof(deliveryRepository));
        _records = records ?? throw new ArgumentNullException(nameof(records));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<UseCaseResult<ResolvedDelivery>> Handle(
        ResolveDeliveryCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var delivery = await _deliveryRepository.GetByOrderIdAsync(command.OrderId, cancellationToken);

        if (delivery is null)
        {
            return UseCaseResult<ResolvedDelivery>.Failure(
                DomainExceptionMapper.NotFound(
                    ApplicationErrorCodes.DeliveryNotFound,
                    "Delivery was not found."));
        }

        var now = _clock.UtcNow;

        try
        {
            delivery.Resolve(command.Outcome, command.Note, now);
        }
        catch (Exception exception) when (exception is DomainException or ArgumentException)
        {
            return UseCaseResult<ResolvedDelivery>.Failure(DomainExceptionMapper.Map(exception));
        }

        await _records.AddAsync(
            RecordEntry.ByAdmin(
                command.AdminId,
                RecordAction.ResolutionRecorded,
                now,
                new RecordSubject(delivery.OrderId, delivery.Id, delivery.RestaurantId),
                note: delivery.ResolutionNote),
            cancellationToken);

        // Delivery and Record entry are saved in one SaveChanges, so they commit atomically.
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return UseCaseResult<ResolvedDelivery>.Success(
            new ResolvedDelivery(delivery.Id, delivery.OrderId, command.Outcome, delivery.ResolutionNote, now));
    }
}
