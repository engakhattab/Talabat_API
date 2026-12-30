namespace Talabat.Domain.Exceptions;

public sealed class NoteRequiredException : DomainException
{
    public NoteRequiredException()
        : base("A note is required for this action.")
    {
    }
}
