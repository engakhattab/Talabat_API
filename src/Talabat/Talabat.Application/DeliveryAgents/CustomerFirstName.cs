namespace Talabat.Application.DeliveryAgents;

/// <summary>
/// The customer's first name as the agent holding the delivery sees it (Phase 6b B2): the full name up to its first
/// space, or the whole name when it is one word. The same rule as the Restaurant Owner's reads (spec 013 Q20), so a
/// person is called the same everywhere; the full name never leaves the API.
/// </summary>
internal static class CustomerFirstName
{
    public static string Of(string fullName)
    {
        var firstSpace = fullName.IndexOf(' ');
        return firstSpace > 0 ? fullName[..firstSpace] : fullName;
    }
}
