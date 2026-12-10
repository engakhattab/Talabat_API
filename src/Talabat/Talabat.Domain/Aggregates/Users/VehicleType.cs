using System.Text.Json.Serialization;

namespace Talabat.Domain.Aggregates.Users;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VehicleType
{
    Bike = 1,
    Motorcycle = 2,
    Car = 3
}
