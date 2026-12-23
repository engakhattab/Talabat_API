using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Talabat.Identity.Pages;

/// <summary>
/// What the <c>_Field</c> partial needs to draw one labelled input of an Identity page, with its error when it has one.
/// The id and name follow the convention of the ASP.NET Core tag helpers (<c>Input.Email</c> → <c>Input_Email</c>), so
/// model binding and the Playwright suites (<c>#Input_Email</c>) keep working.
/// </summary>
public sealed record FieldView(
    string Name,
    string Label,
    string Type,
    string? Value,
    string? Error,
    string? Autocomplete = null,
    bool Wide = false,
    bool Narrow = false)
{
    public string Id => FieldErrors.IdFor(Name);

    public string ErrorId => $"{Id}-error";
}

/// <summary>Reads the one message a field shows: the first error model binding or validation recorded for it.</summary>
public static class FieldErrors
{
    /// <summary>Said when an error carries no words (one that came from an exception).</summary>
    public const string Fallback = "Check this and try again.";

    public static string IdFor(string name) => name.Replace('.', '_');

    public static string? For(ModelStateDictionary modelState, string name)
    {
        if (!modelState.TryGetValue(name, out var entry) || entry.Errors.Count == 0)
        {
            return null;
        }

        return entry.Errors.Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? Fallback;
    }
}
