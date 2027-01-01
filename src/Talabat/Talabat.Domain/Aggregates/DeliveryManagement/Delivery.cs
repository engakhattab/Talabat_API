using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Common;
using Talabat.Domain.Common.Abstractions;
using Talabat.Domain.Exceptions;
using Talabat.Domain.ValueObjects;

namespace Talabat.Domain.Aggregates.DeliveryManagement;

public sealed class Delivery : AuditableEntity
{
    public const int MaxResolutionNoteLength = 500;

    public int Id { get; private set; }

    public int OrderId { get; private set; }

    public int CustomerId { get; private set; }

    public int RestaurantId { get; private set; }

    public string RestaurantName { get; private set; }

    public DeliveryAddressSnapshot RestaurantPickupAddress { get; }

    public int? AssignedAgentId { get; private set; }

    public DeliveryStatus Status { get; private set; }

    public DeliveryAddressSnapshot DeliveryAddress { get; }

    public DateTime? AssignedAt { get; private set; }

    public DateTime? ArrivedAtRestaurantAt { get; private set; }

    public DateTime? PickedUpAt { get; private set; }

    public DateTime? OutForDeliveryAt { get; private set; }

    public DateTime? DeliveredAt { get; private set; }

    public DateTime? CancelledAt { get; private set; }

    public DateTime? FailedAt { get; private set; }

    /// <summary>
    /// The note on a failure (design D13): the Delivery Agent's, which is optional, or that of the Admin who
    /// reported it for them, which is not. Never shown to customers.
    /// </summary>
    public string? FailureReason { get; private set; }

    public FulfillmentReasonCode? FailureReasonCode { get; private set; }

    /// <summary>How the failure was settled; null until an Admin records it (spec 014).</summary>
    public ResolutionOutcome? ResolutionOutcome { get; private set; }

    /// <summary>The Admin's note on the Resolution; never shown to customers.</summary>
    public string? ResolutionNote { get; private set; }

    public DateTime? ResolvedAt { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    private Delivery()
    {
        RestaurantName = string.Empty;
        RestaurantPickupAddress = new DeliveryAddressSnapshot(
            "Materialization",
            "Materialization",
            "0");
        DeliveryAddress = new DeliveryAddressSnapshot(
            "Materialization",
            "Materialization",
            "0");
    }

    public Delivery(
        int orderId,
        int customerId,
        int restaurantId,
        string restaurantName,
        DeliveryAddressSnapshot restaurantPickupAddress,
        DeliveryAddressSnapshot deliveryAddress,
        DateTime createdAt)
    {
        OrderId = Guard.Positive(orderId, nameof(orderId));
        CustomerId = Guard.Positive(customerId, nameof(customerId));
        RestaurantId = Guard.Positive(restaurantId, nameof(restaurantId));
        RestaurantName = Guard.RequiredText(restaurantName, nameof(restaurantName));
        RestaurantPickupAddress = restaurantPickupAddress
            ?? throw new ArgumentNullException(nameof(restaurantPickupAddress));
        DeliveryAddress = deliveryAddress
            ?? throw new ArgumentNullException(nameof(deliveryAddress));
        CreatedAt = Guard.Utc(createdAt, nameof(createdAt));
        Status = DeliveryStatus.PendingAssignment;
    }

    public void AssignAgent(int agentId, DateTime currentTime)
    {
        agentId = Guard.Positive(agentId, nameof(agentId));
        EnsureNotTerminal();

        if (AssignedAgentId.HasValue)
        {
            throw new DeliveryAlreadyAssignedException();
        }

        EnsureStatus(DeliveryStatus.PendingAssignment);
        EnsureTimeNotBefore(currentTime, CreatedAt);

        AssignedAgentId = agentId;
        AssignedAt = currentTime;
        Status = DeliveryStatus.Assigned;
    }

    public void MarkArrivedAtRestaurant(int agentId, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);
        EnsureStatus(DeliveryStatus.Assigned);
        EnsureTimeNotBefore(currentTime, AssignedAt!.Value);

        Status = DeliveryStatus.ArrivedAtRestaurant;
        ArrivedAtRestaurantAt = currentTime;
    }

    public void MarkPickedUp(int agentId, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);
        EnsureStatus(DeliveryStatus.ArrivedAtRestaurant);
        EnsureTimeNotBefore(currentTime, ArrivedAtRestaurantAt!.Value);

        Status = DeliveryStatus.PickedUp;
        PickedUpAt = currentTime;
    }

    public void MarkOutForDelivery(int agentId, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);
        EnsureStatus(DeliveryStatus.PickedUp);
        EnsureTimeNotBefore(currentTime, PickedUpAt!.Value);

        Status = DeliveryStatus.OutForDelivery;
        OutForDeliveryAt = currentTime;
    }

    public void MarkDelivered(int agentId, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);
        EnsureStatus(DeliveryStatus.OutForDelivery);

        DeliveredCore(currentTime);
    }

    /// <summary>
    /// An Admin says the order arrived, for an agent who can't (spec 014 "Acting for others"). Allowed from pickup on:
    /// the agent may never have reported setting out, and then no time is made up for it. The caller frees the agent.
    /// </summary>
    internal void MarkDeliveredForAgent(int agentId, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);

        if (Status is not (DeliveryStatus.PickedUp or DeliveryStatus.OutForDelivery))
        {
            throw new InvalidDeliveryStatusTransitionException();
        }

        DeliveredCore(currentTime);
    }

    private void DeliveredCore(DateTime currentTime)
    {
        EnsureTimeNotBefore(currentTime, GetLastTransitionTime());

        Status = DeliveryStatus.Delivered;
        DeliveredAt = currentTime;
    }

    /// <summary>
    /// The assigned agent gives the delivery back before pickup (design D6). The same row returns to the queue.
    /// </summary>
    public void Release(int agentId, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);

        if (Status is not (DeliveryStatus.Assigned or DeliveryStatus.ArrivedAtRestaurant))
        {
            throw new InvalidDeliveryStatusTransitionException();
        }

        EnsureTimeNotBefore(currentTime, GetLastTransitionTime());

        AssignedAgentId = null;
        AssignedAt = null;
        ArrivedAtRestaurantAt = null;
        Status = DeliveryStatus.PendingAssignment;
    }

    public void Cancel(DateTime currentTime)
    {
        EnsureNotTerminal();

        if (AssignedAgentId.HasValue)
        {
            throw new DeliveryAgentCoordinationRequiredException();
        }

        CancelCore(currentTime);
    }

    /// <summary>
    /// The order was cancelled while an agent held the delivery (design D7, Q20). The agent stays recorded so the
    /// delivery remains in their history; the caller frees the agent.
    /// </summary>
    internal void CancelAssigned(int agentId, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);
        CancelCore(currentTime);
    }

    private void CancelCore(DateTime currentTime)
    {
        if (Status is DeliveryStatus.PickedUp or DeliveryStatus.OutForDelivery)
        {
            throw new InvalidDeliveryStatusTransitionException();
        }

        EnsureTimeNotBefore(currentTime, GetLastTransitionTime());

        Status = DeliveryStatus.Cancelled;
        CancelledAt = currentTime;
    }

    /// <summary>
    /// The drop-off could not be made (design D8, BR-DEL-018), as reported by the assigned agent or by an Admin for
    /// them. Allowed only once the food is with the agent; before pickup the delivery is released instead. The caller
    /// frees the agent.
    /// </summary>
    internal void FailAssigned(int agentId, FulfillmentReasonCode? reasonCode, string? note, DateTime currentTime)
    {
        EnsureNotTerminal();
        EnsureAssignedToAgent(agentId);

        if (Status is not (DeliveryStatus.PickedUp or DeliveryStatus.OutForDelivery))
        {
            throw new InvalidDeliveryStatusTransitionException();
        }

        if (reasonCode is null)
        {
            throw new ReasonCodeRequiredException();
        }

        var validNote = FulfillmentReasons.Validate(reasonCode, note, FulfillmentReasons.DeliveryFail);
        EnsureTimeNotBefore(currentTime, GetLastTransitionTime());

        FailureReasonCode = reasonCode;
        FailureReason = validNote;
        Status = DeliveryStatus.Failed;
        FailedAt = currentTime;
    }

    /// <summary>
    /// Records how a failed delivery was settled (spec 014 "Acting for others"). There is one Resolution per failure,
    /// nothing changes or removes it, and the delivery stays Failed.
    /// </summary>
    public void Resolve(ResolutionOutcome outcome, string? note, DateTime currentTime)
    {
        if (Status != DeliveryStatus.Failed)
        {
            throw new DeliveryNotFailedException();
        }

        if (ResolutionOutcome is not null)
        {
            throw new DeliveryAlreadyResolvedException();
        }

        // JSON lets any number through as an enum value.
        if (!Enum.IsDefined(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unknown resolution outcome.");
        }

        var validNote = Guard.OptionalNote(note, MaxResolutionNoteLength);

        if (outcome == DeliveryManagement.ResolutionOutcome.Other && validNote is null)
        {
            throw new NoteRequiredException();
        }

        EnsureTimeNotBefore(currentTime, FailedAt!.Value);

        ResolutionOutcome = outcome;
        ResolutionNote = validNote;
        ResolvedAt = currentTime;
    }

    public bool IsTerminal()
    {
        return Status is DeliveryStatus.Delivered
            or DeliveryStatus.Cancelled
            or DeliveryStatus.Failed;
    }

    public bool IsActive()
    {
        return Status is DeliveryStatus.Assigned
            or DeliveryStatus.ArrivedAtRestaurant
            or DeliveryStatus.PickedUp
            or DeliveryStatus.OutForDelivery;
    }

    private void EnsureNotTerminal()
    {
        if (IsTerminal())
        {
            throw new DeliveryTerminalStateException();
        }
    }

    private void EnsureAssignedToAgent(int agentId)
    {
        agentId = Guard.Positive(agentId, nameof(agentId));

        if (!AssignedAgentId.HasValue)
        {
            throw new DeliveryNotAssignedException();
        }

        if (AssignedAgentId.Value != agentId)
        {
            throw new DeliveryAgentMismatchException();
        }
    }

    private void EnsureStatus(DeliveryStatus expectedStatus)
    {
        if (Status != expectedStatus)
        {
            throw new InvalidDeliveryStatusTransitionException();
        }
    }

    private DateTime GetLastTransitionTime()
    {
        return OutForDeliveryAt
            ?? PickedUpAt
            ?? ArrivedAtRestaurantAt
            ?? AssignedAt
            ?? CreatedAt;
    }

    private static void EnsureTimeNotBefore(DateTime currentTime, DateTime previousTime)
    {
        Guard.Utc(currentTime, nameof(currentTime));

        // SQL Server datetime2 does not retain DateTimeKind. Persisted UTC values
        // therefore materialize as Unspecified and must be restored to UTC before
        // applying the lifecycle ordering invariant.
        if (previousTime.Kind == DateTimeKind.Unspecified)
        {
            previousTime = DateTime.SpecifyKind(previousTime, DateTimeKind.Utc);
        }
        else
        {
            Guard.Utc(previousTime, nameof(previousTime));
        }

        if (currentTime < previousTime)
        {
            throw new InvalidDeliveryTimestampException();
        }
    }
}
