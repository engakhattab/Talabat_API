using System.Text.Json.Serialization;

namespace Talabat.Domain.Aggregates.RecordEntries;

/// <summary>What was done. Stored as a number, so existing values never change; new actions are added at the end.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecordAction
{
    OrderAccepted = 1,
    OrderRejected = 2,
    PreparationStarted = 3,
    OrderMarkedReady = 4,
    OrderCancelled = 5,
    DeliveryClaimed = 6,
    DeliveryReleased = 7,
    ApplicationApproved = 8,
    ApplicationRejected = 9,
    AgentSuspended = 10,
    AgentReactivated = 11,
    AdminGranted = 12,
    HandlingTaken = 13,
    HandlingTakenOver = 14,
    AgentSent = 15,
    DeliveryFailed = 16,
    OrderDelivered = 17,
    ResolutionRecorded = 18
}
