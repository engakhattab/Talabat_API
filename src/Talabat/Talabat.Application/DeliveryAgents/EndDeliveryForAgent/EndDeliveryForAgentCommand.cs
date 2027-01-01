using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Application.DeliveryAgents.EndDeliveryForAgent;

/// <summary>
/// An Admin ends the order's delivery on behalf of an agent who can't, after pickup (spec 014 "Acting for others").
/// The note says why the Admin did it, and every case needs one.
/// </summary>
public abstract record EndDeliveryForAgentCommand
{
    private EndDeliveryForAgentCommand(int orderId, int adminId, string? note)
    {
        OrderId = orderId;
        AdminId = adminId;
        Note = note;
    }

    public int OrderId { get; }

    public int AdminId { get; }

    public string? Note { get; }

    /// <summary>The drop-off could not be made, for the reason the code names.</summary>
    public sealed record Failed(int OrderId, int AdminId, FulfillmentReasonCode ReasonCode, string? Note)
        : EndDeliveryForAgentCommand(OrderId, AdminId, Note);

    /// <summary>The customer has the order.</summary>
    public sealed record Delivered(int OrderId, int AdminId, string? Note)
        : EndDeliveryForAgentCommand(OrderId, AdminId, Note);
}

/// <summary>The delivery that ended, the agent who was freed and when it ended.</summary>
public sealed record EndedDelivery(int DeliveryId, int OrderId, int AgentId, DateTime EndedAt);
