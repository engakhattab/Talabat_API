namespace Talabat.Identity.Pages.Account;

/// <summary>A mistake that belongs to the whole form rather than to one field: a title and one plain sentence.</summary>
public sealed record FormMessage(string Title, string Detail);
