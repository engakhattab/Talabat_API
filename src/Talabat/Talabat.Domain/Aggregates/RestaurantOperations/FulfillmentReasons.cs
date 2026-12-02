using Talabat.Domain.Exceptions;

namespace Talabat.Domain.Aggregates.RestaurantOperations;

/// <summary>
/// The reason-code lists per action and the note rules (design D13). The system list arrives with the
/// acceptance-deadline job (Phase 11).
/// </summary>
internal static class FulfillmentReasons
{
    public const int MaxNoteLength = 500;

    public static readonly IReadOnlySet<FulfillmentReasonCode> Reject = new HashSet<FulfillmentReasonCode>
    {
        FulfillmentReasonCode.ItemsUnavailable,
        FulfillmentReasonCode.RestaurantBusy,
        FulfillmentReasonCode.RestaurantClosing,
        FulfillmentReasonCode.Other
    };

    public static readonly IReadOnlySet<FulfillmentReasonCode> CustomerCancel = new HashSet<FulfillmentReasonCode>
    {
        FulfillmentReasonCode.ChangedMind,
        FulfillmentReasonCode.OrderedByMistake,
        FulfillmentReasonCode.Other
    };

    public static readonly IReadOnlySet<FulfillmentReasonCode> RestaurantCancel = new HashSet<FulfillmentReasonCode>
    {
        FulfillmentReasonCode.ItemsUnavailable,
        FulfillmentReasonCode.KitchenIssue,
        FulfillmentReasonCode.Other
    };

    public static readonly IReadOnlySet<FulfillmentReasonCode> AdminCancel = new HashSet<FulfillmentReasonCode>
    {
        FulfillmentReasonCode.CustomerRequested,
        FulfillmentReasonCode.RestaurantRequested,
        FulfillmentReasonCode.RestaurantUnresponsive,
        FulfillmentReasonCode.NoDeliveryAgentAvailable,
        FulfillmentReasonCode.SuspectedFraud,
        FulfillmentReasonCode.Other
    };

    public static readonly IReadOnlySet<FulfillmentReasonCode> DeliveryFail = new HashSet<FulfillmentReasonCode>
    {
        FulfillmentReasonCode.CustomerUnreachable,
        FulfillmentReasonCode.WrongAddress,
        FulfillmentReasonCode.CustomerRefused,
        FulfillmentReasonCode.Other
    };

    /// <summary>Checks the code against its action's list and returns the trimmed note (null when blank).</summary>
    public static string? Validate(
        FulfillmentReasonCode? reasonCode,
        string? note,
        IReadOnlySet<FulfillmentReasonCode> allowedCodes)
    {
        if (reasonCode is { } code && !allowedCodes.Contains(code))
        {
            throw new ReasonCodeNotAllowedException(code);
        }

        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        if (reasonCode == FulfillmentReasonCode.Other && trimmedNote is null)
        {
            throw new ReasonNoteRequiredException();
        }

        if (trimmedNote is { Length: > MaxNoteLength })
        {
            throw new ReasonNoteTooLongException(MaxNoteLength);
        }

        return trimmedNote;
    }
}
