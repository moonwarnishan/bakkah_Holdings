using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace BakkahHolding.Web.Helpers;

/// <summary>
/// Reads the first validation message of a field and passes it through the localizer. Data-annotation messages in
/// the public view models are localization keys (for example "public.contact.err.emailRequired"); messages that
/// are not keys are returned as they are (the localizer falls back to the key itself).
/// Usage in a view: <c>@Html.ViewData.FieldError("Email", L)</c>.
/// </summary>
public static class FormErrorExtensions
{
    public static string? FieldError(this ViewDataDictionary viewData, string key, Func<string, string> translate)
    {
        if (viewData.ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0)
        {
            var message = entry.Errors[0].ErrorMessage;
            return string.IsNullOrWhiteSpace(message) ? null : translate(message);
        }
        return null;
    }

    /// <summary>All model-level (empty key) messages, translated.</summary>
    public static IReadOnlyList<string> ModelErrors(this ViewDataDictionary viewData, Func<string, string> translate)
    {
        if (viewData.ModelState.TryGetValue(string.Empty, out var entry))
            return entry.Errors.Select(e => translate(e.ErrorMessage)).Where(m => !string.IsNullOrWhiteSpace(m)).ToList();
        return Array.Empty<string>();
    }
}
