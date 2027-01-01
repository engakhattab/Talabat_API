using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Exceptions;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.DeliveryAgents.EndDeliveryForAgent;

/// <summary>
/// End a delivery for an agent (spec 014 "Acting for others", revising BR-DEL-018): the delivery ends and the agent
/// who holds it becomes Available.
/// </summary>
public sealed class EndDeliveryForAgentHandler
{
    private readonly IDeliveryRepository _deliveryRepository;
    private readonly IUserRepository _userRepository;
    private readonly DeliveryAssignmentDomainService _domainService;
    private readonly IRecordEntryRepository _records;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public EndDeliveryForAgentHandler(
        IDeliveryRepository deliveryRepository,
        IUserRepository userRepository,
        DeliveryAssignmentDomainService domainService,
        IRecordEntryRepository records,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _deliveryRepository = deliveryRepository ?? throw new ArgumentNullException(nameof(deliveryRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _domainService = domainService ?? throw new ArgumentNullException(nameof(domainService));
        _records = records ?? throw new ArgumentNullException(nameof(records));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<UseCaseResult<EndedDelivery>> Handle(
        EndDeliveryForAgentCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var (action, reasonCode) = command switch
        {
            EndDeliveryForAgentCommand.Failed failed =>
                (RecordAction.DeliveryFailed, (FulfillmentReasonCode?)failed.ReasonCode),
            EndDeliveryForAgentCommand.Delivered => (RecordAction.OrderDelivered, null),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };

        // Refused before anything is looked up, so a missing note is the answer also for an unknown order.
        try
        {
            RecordEntry.NormalizeNote(action, command.Note);
        }
        catch (DomainException exception)
        {
            return UseCaseResult<EndedDelivery>.Failure(DomainExceptionMapper.Map(exception));
        }

        var delivery = await _deliveryRepository.GetByOrderIdAsync(command.OrderId, cancellationToken);

        if (delivery is null)
        {
            return UseCaseResult<EndedDelivery>.Failure(
                DomainExceptionMapper.NotFound(
                    ApplicationErrorCodes.DeliveryNotFound,
                    "Delivery was not found."));
        }

        // Asked before the agent is looked up: a delivery that is over may have none, or one who was deleted since.
        if (delivery.IsTerminal())
        {
            return UseCaseResult<EndedDelivery>.Failure(
                DomainExceptionMapper.Map(new DeliveryTerminalStateException()));
        }

        if (delivery.AssignedAgentId is not { } agentId)
        {
            return UseCaseResult<EndedDelivery>.Failure(
                DomainExceptionMapper.Map(new DeliveryNotAssignedException()));
        }

        var agent = await _userRepository.GetByIdAsync(agentId, cancellationToken);

        if (agent is null)
        {
            return UseCaseResult<EndedDelivery>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.UserNotFound, "Agent was not found."));
        }

        var now = _clock.UtcNow;

        try
        {
            if (action == RecordAction.DeliveryFailed)
            {
                _domainService.FailDelivery(delivery, agent, reasonCode, command.Note, now);
            }
            else
            {
                _domainService.CompleteDeliveryForAgent(delivery, agent, now);
            }
        }
        catch (Exception exception) when (exception is DomainException or ArgumentException)
        {
            return UseCaseResult<EndedDelivery>.Failure(DomainExceptionMapper.Map(exception));
        }

        await _records.AddAsync(
            RecordEntry.ByAdmin(
                command.AdminId,
                action,
                now,
                new RecordSubject(delivery.OrderId, delivery.Id, delivery.RestaurantId, agentId),
                reasonCode,
                command.Note),
            cancellationToken);

        // Delivery, agent and Record entry are saved in one SaveChanges, so they commit atomically.
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return UseCaseResult<EndedDelivery>.Success(
            new EndedDelivery(delivery.Id, delivery.OrderId, agentId, now));
    }
}
