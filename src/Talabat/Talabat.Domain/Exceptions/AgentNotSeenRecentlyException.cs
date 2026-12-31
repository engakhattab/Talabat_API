namespace Talabat.Domain.Exceptions;

public sealed class AgentNotSeenRecentlyException : DomainException
{
    public AgentNotSeenRecentlyException()
        : base("Delivery agent has not been seen recently enough to be sent an order.")
    {
    }
}
