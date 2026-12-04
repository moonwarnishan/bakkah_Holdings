using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Localization;

namespace BakkahHolding.Web.Filters;

/// <summary>
/// Annotation messages on entities and view models are translation keys ("val.name.is.required"). This filter swaps every
/// such key in ModelState for the text in the viewer's language right after binding, before the action or the view reads it.
/// Messages that are not keys (already text) are left alone.
/// </summary>
public sealed class LocalizeModelStateFilter : IActionFilter
{
    private readonly ILocalizer _l;

    public LocalizeModelStateFilter(ILocalizer localizer) => _l = localizer;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var entry in context.ModelState.Values)
        {
            if (entry.Errors.Count == 0) continue;
            if (!entry.Errors.Any(e => !string.IsNullOrEmpty(e.ErrorMessage) && _l.Exists(e.ErrorMessage))) continue;

            var items = entry.Errors
                .Select(e => (e.Exception, Message: !string.IsNullOrEmpty(e.ErrorMessage) && _l.Exists(e.ErrorMessage) ? _l[e.ErrorMessage] : e.ErrorMessage))
                .ToList();
            entry.Errors.Clear();
            foreach (var (ex, message) in items)
            {
                if (ex != null && string.IsNullOrEmpty(message)) entry.Errors.Add(ex);
                else entry.Errors.Add(message);
            }
        }
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}

/// <summary>Localized replacements for the framework's English model-binding messages ("The value 'x' is not valid for Price.").</summary>
public sealed class LocalizedModelBindingMessages : IConfigureOptions<MvcOptions>
{
    private readonly LocalizationStore _store;

    public LocalizedModelBindingMessages(LocalizationStore store) => _store = store;

    private string T(string key, params object?[] args)
    {
        var lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en";
        var text = _store.Resolve(lang, key);
        try { return string.Format(CultureInfo.CurrentCulture, text, args); }
        catch (FormatException) { return text; }
    }

    public void Configure(MvcOptions options)
    {
        var p = options.ModelBindingMessageProvider;
        p.SetAttemptedValueIsInvalidAccessor((value, field) => T("val.binding.attemptedInvalid", value, field));
        p.SetNonPropertyAttemptedValueIsInvalidAccessor(value => T("val.binding.valueInvalid", value));
        p.SetUnknownValueIsInvalidAccessor(field => T("val.binding.unknownInvalid", field));
        p.SetNonPropertyUnknownValueIsInvalidAccessor(() => T("val.binding.unknownInvalidGeneric"));
        p.SetValueIsInvalidAccessor(value => T("val.binding.valueInvalid", value));
        p.SetValueMustBeANumberAccessor(field => T("val.binding.mustBeNumber", field));
        p.SetNonPropertyValueMustBeANumberAccessor(() => T("val.binding.mustBeNumberGeneric"));
        p.SetValueMustNotBeNullAccessor(value => T("val.binding.mustNotBeNull", value));
        p.SetMissingBindRequiredValueAccessor(field => T("val.binding.missingRequired", field));
        p.SetMissingKeyOrValueAccessor(() => T("val.binding.missingKeyOrValue"));
    }
}
