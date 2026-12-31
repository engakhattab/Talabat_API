namespace Talabat.Application.Common;

internal static class UtcInput
{
    /// <summary>A time a client gave, as UTC. One given without an offset already counts as UTC.</summary>
    public static DateTime? AsUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Unspecified } unspecified => DateTime.SpecifyKind(unspecified, DateTimeKind.Utc),
        { } other => other.ToUniversalTime()
    };
}
