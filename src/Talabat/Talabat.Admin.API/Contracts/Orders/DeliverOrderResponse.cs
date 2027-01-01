namespace Talabat.Admin.API.Contracts.Orders;

public sealed record DeliverOrderResponse(
    int OrderId,
    int DeliveryId,
    int AgentId,
    string DeliveryStatus,
    DateTime DeliveredAt);
