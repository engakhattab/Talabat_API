using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Exceptions;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.DeliveryAgents.SendAgent;

/// <summary>
/// Send an agent (spec 014 "Acting for others"): an Admin gives the order's delivery to an agent, who isn't asked and
/// can still release it.
/// </summary>
public sealed class SendAgentHandler
{
    private readonly IDeliveryRepository _deliveryRepository;
    private readonly IUserRepository _userRepository;
    private readonly DeliveryAssignmentDomainService _domainService;
    private readonly IRecordEntryRepository _records;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public SendAgentHandler(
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

    public async Task<UseCaseResult<SentAgent>> Handle(
        SendAgentCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var delivery = await _deliveryRepository.GetByOrderIdAsync(command.OrderId, cancellationToken);

        if (delivery is null)
        {
            return UseCaseResult<SentAgent>.Failure(
                DomainExceptionMapper.NotFound(
                    ApplicationErrorCodes.DeliveryNotFound,
                    "Delivery was not found."));
        }

        var agent = await _userRepository.GetByIdAsync(command.AgentId, cancellationToken);

        if (agent is null)
        {
            return AgentNotFound();
        }

        // Only the holder the Admin named is released. Another holder is one the Admin did not know about, and the
        // domain then refuses the delivery as already assigned. A named agent who has given it back needs no release.
        User? released = null;

        if (command.ReleaseAgentId is { } named && delivery.AssignedAgentId == named)
        {
            released = await _userRepository.GetByIdAsync(named, cancellationToken);

            if (released is null)
            {
                return AgentNotFound();
            }
        }

        // Read after the agent. If their state has changed since, the period here refuses them, or the save does because
        // the agent's row changed too.
        var openPeriod = await _userRepository.GetOpenAvailabilityPeriodReadOnlyAsync(agent.Id, cancellationToken);
        var now = _clock.UtcNow;

        try
        {
            _domainService.SendAgent(delivery, agent, openPeriod, now, released);
        }
        catch (Exception exception) when (exception is DomainException or ArgumentException)
        {
            return UseCaseResult<SentAgent>.Failure(DomainExceptionMapper.Map(exception));
        }

        // The release first, so the Record tells it in the order it was done.
        if (released is not null)
        {
            await AddEntryAsync(RecordAction.DeliveryReleased, released.Id);
        }

        await AddEntryAsync(RecordAction.AgentSent, agent.Id);

        // Delivery, both agents and the entries are saved in one SaveChanges, so they commit atomically.
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return UseCaseResult<SentAgent>.Success(
            new SentAgent(delivery.Id, delivery.OrderId, agent.Id, released?.Id));

        Task AddEntryAsync(RecordAction action, int personId) =>
            _records.AddAsync(
                RecordEntry.ByAdmin(
                    command.AdminId,
                    action,
                    now,
                    new RecordSubject(delivery.OrderId, delivery.Id, delivery.RestaurantId, personId)),
                cancellationToken);
    }

    private static UseCaseResult<SentAgent> AgentNotFound() =>
        UseCaseResult<SentAgent>.Failure(
            DomainExceptionMapper.NotFound(ApplicationErrorCodes.UserNotFound, "Agent was not found."));
}
