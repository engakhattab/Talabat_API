using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.Exceptions;

namespace Talabat.Domain.DomainServices.DeliveryManagement;

public sealed class DeliveryAssignmentDomainService
{
    public void Assign(
        Delivery delivery,
        User agent,
        DateTime currentTime)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(agent);

        if (!agent.IsAvailable())
        {
            throw new AgentNotAvailableException();
        }

        delivery.AssignAgent(agent.Id, currentTime);
        agent.MarkBusy();
    }

    public void CompleteDelivery(
        Delivery delivery,
        User agent,
        DateTime currentTime)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(agent);

        EnsureAssignedBusyAgent(delivery, agent);
        delivery.MarkDelivered(agent.Id, currentTime);
        agent.MarkAvailable();
    }

    /// <summary>Release (D6): the delivery returns to the queue and its agent becomes Available.</summary>
    public void ReleaseDelivery(
        Delivery delivery,
        User agent,
        DateTime currentTime)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(agent);

        EnsureAssignedBusyAgent(delivery, agent);
        delivery.Release(agent.Id, currentTime);
        agent.MarkAvailable();
    }

    /// <summary>
    /// The order was cancelled (D7): its delivery is cancelled and an assigned agent becomes Available. Pass the
    /// assigned agent, or null when the delivery is still pending.
    /// </summary>
    public void CancelDelivery(
        Delivery delivery,
        User? agent,
        DateTime currentTime)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        if (agent is null)
        {
            delivery.Cancel(currentTime);
            return;
        }

        EnsureAssignedBusyAgent(delivery, agent);
        delivery.CancelAssigned(agent.Id, currentTime);
        agent.MarkAvailable();
    }

    public void FailDelivery(
        Delivery delivery,
        User agent,
        FulfillmentReasonCode? reasonCode,
        string? note,
        DateTime currentTime)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(agent);

        EnsureAssignedBusyAgent(delivery, agent);
        delivery.FailAssigned(agent.Id, reasonCode, note, currentTime);
        agent.MarkAvailable();
    }

    private static void EnsureAssignedBusyAgent(Delivery delivery, User agent)
    {
        if (!delivery.AssignedAgentId.HasValue)
        {
            throw new DeliveryNotAssignedException();
        }

        if (delivery.AssignedAgentId.Value != agent.Id)
        {
            throw new DeliveryAgentMismatchException();
        }

        if (agent.DeliveryAgentStatus != DeliveryAgentStatus.Busy)
        {
            throw new AgentNotAvailableException();
        }
    }
}
