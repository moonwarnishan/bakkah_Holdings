using Microsoft.AspNetCore.Mvc.RazorPages;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Common;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Views;

/// <summary>
/// Base class of Razor Pages (Identity area) (set with @inherits in the _ViewImports files). Gives views:
/// <c>@L("key")</c> localized text, <c>Lang</c>, <c>Can("permission")</c>, <c>Site</c> (cached settings),
/// <c>Pick(en, bn)</c> bilingual content and <c>Money(amount)</c> using the configured currency.
/// Services are resolved lazily from the request container so views that never use them pay nothing.
/// </summary>
public abstract class BakkahPage : Page
{
    private ILocalizer? _localizer;
    private IViewPermission? _permission;
    private ISiteSettings? _settings;
    private IMoneyFormatter? _money;

    private ILocalizer Localizer => _localizer ??= HttpContext.RequestServices.GetRequiredService<ILocalizer>();
    private IViewPermission Permission => _permission ??= HttpContext.RequestServices.GetRequiredService<IViewPermission>();

    /// <summary>Cached site settings (branding, contact, currency, ...). Never read Setting rows in views.</summary>
    public SiteSettingsModel Site => (_settings ??= HttpContext.RequestServices.GetRequiredService<ISiteSettings>()).Current;

    /// <summary>"en" or "bn".</summary>
    public string Lang => Localizer.Language;

    public bool IsBangla => Localizer.IsBangla;

    /// <summary>Localized text: current language, then English, then the key.</summary>
    public string L(string key) => Localizer[key];

    public string L(string key, params object?[] args) => Localizer.Get(key, args);

    /// <summary>True when the signed-in user holds the permission (SuperAdmin always).</summary>
    public bool Can(string permission) => Permission.Can(permission);

    /// <summary>Bangla text when the language is Bangla and it is not empty, otherwise English.</summary>
    public string Pick(string? en, string? bn) => Bilingual.Pick(Lang, en, bn);

    public string Pick(BilingualText text) => text.Get(Lang);

    /// <summary>Formats money with the configured symbol, position, grouping and language digits.</summary>
    public string Money(decimal amount, string? currencyCode = null) =>
        (_money ??= HttpContext.RequestServices.GetRequiredService<IMoneyFormatter>()).Format(amount, Lang, currencyCode);

    /// <summary>"light", "dark" or "" (follow system) for the html data-theme attribute, from the theme cookie then the default.</summary>
    public string ThemeAttribute
    {
        get
        {
            var cookie = HttpContext.Request.Cookies["bk-theme"];
            if (cookie is "light" or "dark") return cookie;
            var def = Site.Localization.DefaultTheme;
            return def is "light" or "dark" ? def : "";
        }
    }
}
