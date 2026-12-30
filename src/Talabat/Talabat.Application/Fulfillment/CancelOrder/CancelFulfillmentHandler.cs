using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Exceptions;
using Talabat.Domain.Interfaces;

namespace Talabat.Application.Fulfillment.CancelOrder;

/// <summary>
/// The restaurant or an Admin cancels an order before hand-over (design D7). The order's delivery, if any, is
/// cancelled too and an assigned agent becomes Available; all of it commits in one transaction (D12).
/// </summary>
public sealed class CancelFulfillmentHandler
{
    private readonly IOrderFulfillmentRepository _fulfillmentRepository;
    private readonly IDeliveryRepository _deliveryRepository;
    private readonly IUserRepository _userRepository;
    private readonly DeliveryAssignmentDomainService _domainService;
    private readonly IRecordEntryRepository _records;
    private readonly IClock _clock;
    private readonly IUnitOfWork _unitOfWork;

    public CancelFulfillmentHandler(
        IOrderFulfillmentRepository fulfillmentRepository,
        IDeliveryRepository deliveryRepository,
        IUserRepository userRepository,
        DeliveryAssignmentDomainService domainService,
        IRecordEntryRepository records,
        IClock clock,
        IUnitOfWork unitOfWork)
    {
        _fulfillmentRepository = fulfillmentRepository ?? throw new ArgumentNullException(nameof(fulfillmentRepository));
        _deliveryRepository = deliveryRepository ?? throw new ArgumentNullException(nameof(deliveryRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _domainService = domainService ?? throw new ArgumentNullException(nameof(domainService));
        _records = records ?? throw new ArgumentNullException(nameof(records));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    public async Task<UseCaseResult<CancelledFulfillment>> Handle(
        CancelFulfillmentCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var fulfillment = await _fulfillmentRepository.GetByOrderIdAsync(command.OrderId, cancellationToken);
        if (fulfillment is null)
        {
            return UseCaseResult<CancelledFulfillment>.Failure(
                DomainExceptionMapper.NotFound(ApplicationErrorCodes.OrderNotFound, "Order was not found."));
        }

        var delivery = await _deliveryRepository.GetByOrderIdAsync(fulfillment.OrderId, cancellationToken);
        User? agent = null;
        if (delivery?.AssignedAgentId is { } agentId)
        {
            agent = await _userRepository.GetByIdAsync(agentId, cancellationToken);
            if (agent is null)
            {
                return UseCaseResult<CancelledFulfillment>.Failure(
                    DomainExceptionMapper.NotFound(ApplicationErrorCodes.UserNotFound, "Agent was not found."));
            }
        }

        var now = _clock.UtcNow;

        try
        {
            switch (command.Actor)
            {
                case FulfillmentActor.Restaurant restaurant:
                    fulfillment.CancelByRestaurant(restaurant.RestaurantId, command.ReasonCode, command.Note, now);
                    break;
                case FulfillmentActor.Admin:
                    fulfillment.CancelByAdmin(command.ReasonCode, command.Note, now);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(command), command.Actor, "Unknown fulfillment actor.");
            }

            if (delivery is not null)
            {
                _domainService.CancelDelivery(delivery, agent, now);
            }
        }
        catch (Exception exception) when (exception is DomainException or ArgumentException)
        {
            return UseCaseResult<CancelledFulfillment>.Failure(DomainExceptionMapper.Map(exception));
        }

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _records.AddIfAdminAsync(
                command.Actor,
                RecordAction.OrderCancelled,
                now,
                new RecordSubject(fulfillment.OrderId, delivery?.Id, fulfillment.RestaurantId, agent?.Id),
                ct,
                fulfillment.ReasonCode,
                fulfillment.ReasonNote);
            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return UseCaseResult<CancelledFulfillment>.Success(new CancelledFulfillment(
            fulfillment.OrderId,
            fulfillment.CancelledBy!.Value,
            fulfillment.ReasonCode!.Value,
            now));
    }
}
