namespace Talabat.Domain.Exceptions;

/// <summary>An Opening Hours range whose start equals its end (spec 013 Q15): neither "closed all day" nor "24 hours".</summary>
public sealed class InvalidOpeningHoursException : DomainException
{
    public InvalidOpeningHoursException()
        : base("Opening hours must start and end at different times.")
    {
    }
}
