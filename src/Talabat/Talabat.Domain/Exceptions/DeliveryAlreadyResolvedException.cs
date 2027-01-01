namespace Talabat.Domain.Exceptions;

public sealed class DeliveryAlreadyResolvedException : DomainException
{
    public DeliveryAlreadyResolvedException()
        : base("This delivery failure already has a resolution.")
    {
    }
}
