using Microsoft.AspNetCore.Mvc.Razor;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Common;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Views;

/// <summary>
/// Base class of every MVC view (set with @inherits in the _ViewImports files). Gives views:
/// <c>@L("key")</c> localized text, <c>Lang</c>, <c>Can("permission")</c>, <c>Site</c> (cached settings),
/// <c>Pick(en, bn)</c> bilingual content and <c>Money(amount)</c> using the configured currency.
/// Services are resolved lazily from the request container so views that never use them pay nothing.
/// </summary>
public abstract class BakkahRazorPage<TModel> : RazorPage<TModel>
{
    private ILocalizer? _localizer;
    private IViewPermission? _permission;
    private ISiteSettings? _settings;
    private IMoneyFormatter? _money;

    private ILocalizer Localizer => _localizer ??= Context.RequestServices.GetRequiredService<ILocalizer>();
    private IViewPermission Permission => _permission ??= Context.RequestServices.GetRequiredService<IViewPermission>();

    /// <summary>Cached site settings (branding, contact, currency, ...). Never read Setting rows in views.</summary>
    public SiteSettingsModel Site => (_settings ??= Context.RequestServices.GetRequiredService<ISiteSettings>()).Current;

    /// <summary>"en" or "bn".</summary>
    public string Lang => Localizer.Language;

    public bool IsBangla => Localizer.IsBangla;

    /// <summary>Localized text: current language, then English, then the key.</summary>
    public string L(string key) => Localizer[key];

    /// <summary>True when the key has a translation.</summary>
    public bool HasKey(string key) => Localizer.Exists(key);

    public string L(string key, params object?[] args) => Localizer.Get(key, args);

    /// <summary>Renders a flash (TempData) message in the viewer's language. Controllers store either a translation key,
    /// optionally followed by arguments ("key|arg1|arg2"), or already-localized text, which is shown as is.</summary>
    public string Flash(object? value)
    {
        var text = value?.ToString();
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var parts = text.Split('|');
        return Localizer.Exists(parts[0]) ? Localizer.Get(parts[0], parts.Skip(1).Cast<object?>().ToArray()) : text;
    }

    /// <summary>True when the signed-in user holds the permission (SuperAdmin always).</summary>
    public bool Can(string permission) => Permission.Can(permission);

    /// <summary>Bangla text when the language is Bangla and it is not empty, otherwise English.</summary>
    public string Pick(string? en, string? bn) => Bilingual.Pick(Lang, en, bn);

    public string Pick(BilingualText text) => text.Get(Lang);

    /// <summary>Formats money with the configured symbol, position, grouping and language digits.</summary>
    public string Money(decimal amount, string? currencyCode = null) =>
        (_money ??= Context.RequestServices.GetRequiredService<IMoneyFormatter>()).Format(amount, Lang, currencyCode);

    /// <summary>Whole/decimal number with grouping separators and language digits (same digits as <see cref="Money"/>).</summary>
    public string Num(decimal value, int decimals = 0)
    {
        var text = value.ToString("N" + decimals, System.Globalization.CultureInfo.InvariantCulture);
        return IsBangla ? MoneyFormatter.ToBanglaDigits(text) : text;
    }

    public string Num(long value) => Num((decimal)value);

    /// <summary>Date/time in the given .NET format using the page language (Bangla month names and digits when Bangla).</summary>
    public string Date(DateTime? value, string format = "d MMM yyyy")
    {
        if (!value.HasValue) return string.Empty;
        System.Globalization.CultureInfo culture;
        try { culture = System.Globalization.CultureInfo.GetCultureInfo(IsBangla ? "bn-BD" : "en-GB"); }
        catch (System.Globalization.CultureNotFoundException) { culture = System.Globalization.CultureInfo.InvariantCulture; }
        var text = value.Value.ToString(format, culture);
        return IsBangla ? MoneyFormatter.ToBanglaDigits(text) : text;
    }

    /// <summary>UTC timestamp shown in business time (Asia/Dhaka, never the server zone) with page-language month names and digits.</summary>
    public string LocalDateTime(DateTime? utc, string format = "d MMM yyyy, HH:mm") =>
        utc.HasValue ? Date(BakkahHolding.Web.Helpers.DisplayTime.ToLocal(utc.Value), format) : string.Empty;

    /// <summary>Calendar date or an en dash-free "-" when empty.</summary>
    public string DateOrDash(DateTime? value, string format = "d MMM yyyy") => value.HasValue ? Date(value, format) : "-";

    /// <summary>
    /// Current page (path + query) for the language switch links. Any returnUrl parameter is dropped so an
    /// attacker-supplied external address is never echoed into the page.
    /// </summary>
    public string LangReturnUrl
    {
        get
        {
            var req = Context.Request;
            var kept = req.Query.Where(q => !q.Key.Equals("returnUrl", StringComparison.OrdinalIgnoreCase))
                .SelectMany(q => q.Value.Select(v => Uri.EscapeDataString(q.Key) + "=" + Uri.EscapeDataString(v ?? string.Empty)));
            var query = string.Join("&", kept);
            return Uri.EscapeDataString(req.Path + (query.Length > 0 ? "?" + query : string.Empty));
        }
    }

    /// <summary>"light", "dark" or "" (follow system) for the html data-theme attribute, from the theme cookie then the default.</summary>
    public string ThemeAttribute
    {
        get
        {
            var cookie = Context.Request.Cookies["bk-theme"];
            if (cookie is "light" or "dark") return cookie;
            var def = Site.Localization.DefaultTheme;
            return def is "light" or "dark" ? def : "";
        }
    }
}
