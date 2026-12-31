using System.Text.Json.Serialization;

namespace Talabat.Domain.DomainServices.StuckOrders;

/// <summary>Why a Stuck Order needs a person (spec 014, "Stuck Orders and Handling"). An order has at most one.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StuckOrderProblem
{
    KitchenNotAnswering = 1,
    KitchenSlow = 2,
    NoAgent = 3,
    AgentNotArrived = 4,
    FoodNotPickedUp = 5,
    DropOffLate = 6,
    DeliveryFailed = 7
}
