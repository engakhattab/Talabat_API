namespace Talabat.Admin.API.Contracts.Orders;

/// <summary>A note saying how the Admin knows the order arrived. Required.</summary>
public sealed record DeliverOrderRequest(string? Note);
