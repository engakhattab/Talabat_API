using System.Text.Json.Serialization;
using Talabat.Domain.Aggregates.RestaurantOperations;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>
/// A delivery-failure reason code (design D13) and a note saying why the Admin reports it. Both are required.
/// </summary>
public sealed record FailDeliveryRequest([property: JsonRequired] FulfillmentReasonCode ReasonCode, string? Note);
