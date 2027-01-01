using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Common;
using Talabat.Domain.Exceptions;

namespace Talabat.Domain.Aggregates.RecordEntries;

/// <summary>
/// One line of the Record: who did what, when, to whom and why (ADR-0003). Entries are only ever added, so nothing
/// here changes one.
/// </summary>
public sealed class RecordEntry
{
    public const int MaxNoteLength = 500;

    // Spec 014 "Notes" (Q29): these actions must say why. Later tickets add to the set.
    private static readonly HashSet<RecordAction> ActionsThatNeedANote =
        [RecordAction.AgentSuspended, RecordAction.DeliveryFailed, RecordAction.OrderDelivered];

    private RecordEntry()
    {
    }

    public int Id { get; private set; }

    public DateTime OccurredAt { get; private set; }

    public RecordActor Actor { get; private set; }

    /// <summary>The Admin's or agent's user id; null for the operator.</summary>
    public int? ActorId { get; private set; }

    public RecordAction Action { get; private set; }

    public int? OrderId { get; private set; }

    public int? DeliveryId { get; private set; }

    public int? RestaurantId { get; private set; }

    public int? PersonId { get; private set; }

    public FulfillmentReasonCode? ReasonCode { get; private set; }

    public string? Note { get; private set; }

    public static RecordEntry ByAdmin(
        int adminId,
        RecordAction action,
        DateTime occurredAt,
        RecordSubject about,
        FulfillmentReasonCode? reasonCode = null,
        string? note = null)
    {
        return Create(
            RecordActor.Admin, Guard.Positive(adminId, nameof(adminId)), action, occurredAt, about, reasonCode, note);
    }

    public static RecordEntry ByDeliveryAgent(
        int agentId,
        RecordAction action,
        DateTime occurredAt,
        RecordSubject about)
    {
        return Create(
            RecordActor.DeliveryAgent, Guard.Positive(agentId, nameof(agentId)), action, occurredAt, about, null, null);
    }

    /// <summary>An action run from the server's command line, which no account performs.</summary>
    public static RecordEntry ByOperator(RecordAction action, DateTime occurredAt, RecordSubject about) =>
        Create(RecordActor.Operator, null, action, occurredAt, about, null, null);

    private static RecordEntry Create(
        RecordActor actor,
        int? actorId,
        RecordAction action,
        DateTime occurredAt,
        RecordSubject about,
        FulfillmentReasonCode? reasonCode,
        string? note)
    {
        ArgumentNullException.ThrowIfNull(about);

        return new RecordEntry
        {
            OccurredAt = Guard.Utc(occurredAt, nameof(occurredAt)),
            Actor = actor,
            ActorId = actorId,
            Action = action,
            OrderId = IdOrNone(about.OrderId, nameof(about.OrderId)),
            DeliveryId = IdOrNone(about.DeliveryId, nameof(about.DeliveryId)),
            RestaurantId = IdOrNone(about.RestaurantId, nameof(about.RestaurantId)),
            PersonId = IdOrNone(about.PersonId, nameof(about.PersonId)),
            ReasonCode = reasonCode,
            Note = NormalizeNote(action, note)
        };
    }

    private static int? IdOrNone(int? id, string name) => id is { } value ? Guard.Positive(value, name) : null;

    /// <summary>
    /// The note as an entry for <paramref name="action"/> keeps it. A use case may call this before it looks anything
    /// up, so a missing note is refused as such.
    /// </summary>
    public static string? NormalizeNote(RecordAction action, string? note)
    {
        var trimmed = Guard.OptionalText(note);

        if (trimmed is null && ActionsThatNeedANote.Contains(action))
        {
            throw new NoteRequiredException();
        }

        return trimmed?.Length > MaxNoteLength
            ? throw new ReasonNoteTooLongException(MaxNoteLength)
            : trimmed;
    }
}
