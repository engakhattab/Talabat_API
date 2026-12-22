using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Catalog;

namespace Talabat.Infrastructure.Time;

public sealed class RestaurantLocalTimeProvider : IRestaurantLocalTimeProvider
{
    private static readonly TimeZoneInfo RestaurantTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    public TimeOnly GetLocalTime(Restaurant restaurant, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(restaurant);

        return ToRestaurantLocalTime(utcNow);
    }

    /// <summary>Every restaurant keeps Cairo time; the read side uses this without loading an aggregate.</summary>
    internal static TimeOnly ToRestaurantLocalTime(DateTime utcNow) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, RestaurantTimeZone));
}
