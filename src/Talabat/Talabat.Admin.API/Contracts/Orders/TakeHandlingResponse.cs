namespace Talabat.Admin.API.Contracts.Orders;

public sealed record TakeHandlingResponse(int OrderId, DateTime TakenAt);
