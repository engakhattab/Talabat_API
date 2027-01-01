namespace Talabat.Domain.Exceptions;

public sealed class DeliveryNotFailedException : DomainException
{
    public DeliveryNotFailedException()
        : base("Only a failed delivery can be resolved.")
    {
    }
}
