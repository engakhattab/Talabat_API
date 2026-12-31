namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>
/// An empty body takes an order that nobody else is Handling. <c>takeOverFromId</c> names the Admin to take it over from.
/// </summary>
public sealed record TakeHandlingRequest(int? TakeOverFromId);
