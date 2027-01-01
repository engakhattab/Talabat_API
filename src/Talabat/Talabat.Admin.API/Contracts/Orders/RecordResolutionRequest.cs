using System.Text.Json.Serialization;
using Talabat.Domain.Aggregates.DeliveryManagement;

namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>How the failure was settled, and a note, required when the outcome is Other.</summary>
public sealed record RecordResolutionRequest([property: JsonRequired] ResolutionOutcome Outcome, string? Note = null);
