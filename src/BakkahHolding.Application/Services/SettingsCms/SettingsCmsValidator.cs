using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using BakkahHolding.Application.Common;
using BakkahHolding.Application.Settings;

namespace BakkahHolding.Application.Services.SettingsCms;

/// <summary>
/// Server-side validation and normalisation of the admin settings screens (M3). Pure and synchronous so it can be
/// unit tested. Messages come from the localizer keys "settings.err.*" through <c>L</c>.
/// </summary>
public static class SettingsCmsValidator
{
    /// <summary>The groups the Settings CMS screens may write. Payment settings belong to the payments module.</summary>
    public static readonly IReadOnlySet<string> EditableGroups = new HashSet<string>(StringComparer.Ordinal)
    {
        SettingKeys.Groups.Branding, SettingKeys.Groups.Theme, SettingKeys.Groups.Contact, SettingKeys.Groups.Social,
        SettingKeys.Groups.Footer, SettingKeys.Groups.Seo, SettingKeys.Groups.Localization, SettingKeys.Groups.EmailBranding
    };

    private static readonly string[] BooleanKeys =
    {
        SettingKeys.Footer.ShowNewsletter, SettingKeys.Localization.DarkModeEnabled
    };

    private static readonly string[] AllowedMapHosts =
    {
        "google.com", "www.google.com", "maps.google.com", "openstreetmap.org", "www.openstreetmap.org"
    };

    private static readonly Regex PhonePattern = new(@"^[0-9+()\-.\s]{0,30}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex WhatsAppPattern = new(@"^\+?[0-9\s\-()]{0,20}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex HandlePattern = new(@"^@?[A-Za-z0-9_]{1,15}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SocialKeyPattern = new(@"^[a-z0-9_-]{1,30}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex CurrencyCodePattern = new(@"^[A-Za-z]{3}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PathUnsafe = new("[\\s<>\"'`\\\\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public const int MaxSocialLinks = 20;

    /// <summary>
    /// Validates and normalises <paramref name="posted"/> (keys of one group). Returns the normalised values and fills
    /// <paramref name="errors"/> (setting key to message).
    /// </summary>
    public static Dictionary<string, string> Validate(
        string group, IReadOnlyDictionary<string, string?> posted, Func<string, string> L, out Dictionary<string, string> errors)
    {
        var err = new Dictionary<string, string>(StringComparer.Ordinal);
        var v = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, raw) in posted) v[k] = (raw ?? string.Empty).Trim();

        foreach (var key in BooleanKeys.Where(v.ContainsKey))
            v[key] = string.Equals(v[key], "true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";

        string? Get(string key) => v.TryGetValue(key, out var s) ? s : null;
        void Fail(string key, string why) { if (!err.ContainsKey(key)) err[key] = why; }
        void Required(string key) { if (Get(key) is { Length: 0 }) Fail(key, L("settings.err.required")); }
        void Max(string key, int max)
        {
            if (Get(key) is { } s && s.Length > max)
                Fail(key, L("settings.err.maxLength").Replace("{0}", max.ToString(CultureInfo.InvariantCulture)));
        }
        void Asset(string key)
        {
            if (Get(key) is { Length: > 0 } s && !IsLocalPathOrHttpUrl(s)) Fail(key, L("settings.err.invalidPath"));
            Max(key, 500);
        }
        void Email(string key)
        {
            if (Get(key) is { Length: > 0 } s && !IsEmail(s)) Fail(key, L("settings.err.invalidEmail"));
        }
        void Choice(string key, params string[] allowed)
        {
            if (Get(key) is { } s && !allowed.Contains(s)) Fail(key, L("settings.err.invalidChoice"));
        }
        void Coordinate(string key, int limit)
        {
            if (Get(key) is { Length: > 0 } s
                && (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || Math.Abs(d) > limit))
                Fail(key, L("settings.err.invalidNumber"));
        }

        switch (group)
        {
            case SettingKeys.Groups.Branding:
                Required(SettingKeys.Branding.SiteNameEn);
                foreach (var k in new[] { SettingKeys.Branding.SiteNameEn, SettingKeys.Branding.SiteNameBn }) Max(k, 200);
                foreach (var k in new[] { SettingKeys.Branding.TaglineEn, SettingKeys.Branding.TaglineBn }) Max(k, 300);
                foreach (var k in new[] { SettingKeys.Branding.HeroTitleEn, SettingKeys.Branding.HeroTitleBn }) Max(k, 200);
                foreach (var k in new[] { SettingKeys.Branding.HeroSubtitleEn, SettingKeys.Branding.HeroSubtitleBn }) Max(k, 500);
                foreach (var k in new[] { SettingKeys.Branding.LogoLight, SettingKeys.Branding.LogoDark, SettingKeys.Branding.Favicon, SettingKeys.Branding.HeroImage }) Asset(k);
                Required(SettingKeys.Branding.LogoLight);
                if (Get(SettingKeys.Branding.WebsiteUrl) is { } url)
                {
                    var ok = SafeUrl.HttpOrNull(url);
                    if (ok == null) Fail(SettingKeys.Branding.WebsiteUrl, L("settings.err.invalidUrl"));
                    else v[SettingKeys.Branding.WebsiteUrl] = ok.TrimEnd('/');
                }
                break;

            case SettingKeys.Groups.Contact:
                if (Get(SettingKeys.Contact.Phone) is { } phone && !PhonePattern.IsMatch(phone)) Fail(SettingKeys.Contact.Phone, L("settings.err.invalidPhone"));
                if (Get(SettingKeys.Contact.WhatsApp) is { } wa && !WhatsAppPattern.IsMatch(wa)) Fail(SettingKeys.Contact.WhatsApp, L("settings.err.invalidPhone"));
                Email(SettingKeys.Contact.Email);
                foreach (var k in new[] { SettingKeys.Contact.AddressEn, SettingKeys.Contact.AddressBn }) Max(k, 500);
                foreach (var k in new[] { SettingKeys.Contact.OfficeHoursEn, SettingKeys.Contact.OfficeHoursBn }) Max(k, 200);
                if (Get(SettingKeys.Contact.MapEmbedUrl) is { Length: > 0 } map)
                {
                    var safe = SafeUrl.HttpOrNull(map);
                    if (safe == null || !safe.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        || !AllowedMapHosts.Contains(new Uri(safe).Host, StringComparer.OrdinalIgnoreCase))
                        Fail(SettingKeys.Contact.MapEmbedUrl, L("settings.err.invalidMap"));
                    else v[SettingKeys.Contact.MapEmbedUrl] = safe;
                }
                Coordinate(SettingKeys.Contact.MapLatitude, 90);
                Coordinate(SettingKeys.Contact.MapLongitude, 180);
                break;

            case SettingKeys.Groups.Social:
                if (v.TryGetValue(SettingKeys.Social.Links, out var json))
                {
                    var normalized = NormalizeSocialLinks(json, L, out var socialError);
                    if (socialError != null) Fail(SettingKeys.Social.Links, socialError);
                    else v[SettingKeys.Social.Links] = normalized;
                }
                break;

            case SettingKeys.Groups.Footer:
                foreach (var k in new[] { SettingKeys.Footer.AboutEn, SettingKeys.Footer.AboutBn }) Max(k, 1000);
                foreach (var k in new[] { SettingKeys.Footer.CopyrightEn, SettingKeys.Footer.CopyrightBn }) Max(k, 300);
                break;

            case SettingKeys.Groups.Seo:
                foreach (var k in new[] { SettingKeys.Seo.TitleEn, SettingKeys.Seo.TitleBn }) Max(k, 120);
                foreach (var k in new[] { SettingKeys.Seo.DescriptionEn, SettingKeys.Seo.DescriptionBn }) Max(k, 320);
                Max(SettingKeys.Seo.Keywords, 500);
                Asset(SettingKeys.Seo.OgImage);
                if (Get(SettingKeys.Seo.TwitterHandle) is { Length: > 0 } handle)
                {
                    if (!HandlePattern.IsMatch(handle)) Fail(SettingKeys.Seo.TwitterHandle, L("settings.err.invalidHandle"));
                    else v[SettingKeys.Seo.TwitterHandle] = handle.StartsWith('@') ? handle : "@" + handle;
                }
                break;

            case SettingKeys.Groups.Localization:
                Choice(SettingKeys.Localization.DefaultLanguage, "en", "bn");
                Choice(SettingKeys.Localization.DefaultTheme, "light", "dark", "system");
                Choice(SettingKeys.Localization.CurrencyPosition, "before", "after");
                Choice(SettingKeys.Localization.DigitGrouping, "international", "lakhcrore");
                if (Get(SettingKeys.Localization.CurrencyCode) is { } code)
                {
                    if (!CurrencyCodePattern.IsMatch(code)) Fail(SettingKeys.Localization.CurrencyCode, L("settings.err.invalidCurrency"));
                    else v[SettingKeys.Localization.CurrencyCode] = code.ToUpperInvariant();
                }
                if (Get(SettingKeys.Localization.CurrencySymbol) is { } sym
                    && (sym.Length > 5 || sym.Any(c => char.IsControl(c) || c is '<' or '>' or '"' or '\'' or '&')))
                    Fail(SettingKeys.Localization.CurrencySymbol, L("settings.err.invalidSymbol"));
                if (Get(SettingKeys.Localization.CurrencyDecimals) is { } dec
                    && (!int.TryParse(dec, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) || d < 0 || d > 4))
                    Fail(SettingKeys.Localization.CurrencyDecimals, L("settings.err.invalidDecimals"));
                if (Get(SettingKeys.Localization.DarkModeEnabled) == "false" && Get(SettingKeys.Localization.DefaultTheme) == "dark")
                    Fail(SettingKeys.Localization.DefaultTheme, L("settings.err.darkDisabled"));
                break;

            case SettingKeys.Groups.EmailBranding:
                foreach (var k in new[] { SettingKeys.EmailBranding.FromNameEn, SettingKeys.EmailBranding.FromNameBn }) Max(k, 100);
                Email(SettingKeys.EmailBranding.SupportEmail);
                if (Get(SettingKeys.EmailBranding.HeaderColor) is { } hc && !ThemeTokens.IsSafeColor(hc))
                    Fail(SettingKeys.EmailBranding.HeaderColor, L("settings.err.invalidColor"));
                Asset(SettingKeys.EmailBranding.LogoUrl);
                foreach (var k in new[] { SettingKeys.EmailBranding.FooterEn, SettingKeys.EmailBranding.FooterBn }) Max(k, 300);
                break;

            case SettingKeys.Groups.Theme:
                foreach (var key in v.Keys.ToList())
                {
                    if (key == SettingKeys.Theme.FontFamily)
                    {
                        if (!ThemeTokens.IsSafeFontFamily(v[key])) Fail(key, L("settings.err.invalidFont"));
                    }
                    else if (!ThemeTokens.IsSafeColor(v[key])) Fail(key, L("settings.err.invalidColor"));
                }
                break;

            default:
                err[group] = L("settings.err.invalidChoice");
                break;
        }

        errors = err;
        return v;
    }

    /// <summary>True for a site-relative path ("/images/x.png") or an absolute http(s) URL, with no markup characters.</summary>
    public static bool IsLocalPathOrHttpUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.StartsWith('/'))
            return !value.StartsWith("//", StringComparison.Ordinal) && !PathUnsafe.IsMatch(value) && !value.Contains("..", StringComparison.Ordinal);
        return SafeUrl.HttpOrNull(value) != null && !PathUnsafe.IsMatch(value);
    }

    public static bool IsEmail(string value)
    {
        if (value.Length > 254 || value.Any(char.IsWhiteSpace)) return false;
        try
        {
            var addr = new MailAddress(value);
            return addr.Address == value && addr.Host.Contains('.');
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed class SocialRow
    {
        public string? Key { get; set; }
        public string? Url { get; set; }
        public string? LabelEn { get; set; }
        public string? LabelBn { get; set; }
    }

    private static readonly JsonSerializerOptions SocialJson = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    /// <summary>Parses the posted JSON array, validates each row and re-serialises it in the canonical form.</summary>
    public static string NormalizeSocialLinks(string json, Func<string, string> L, out string? error)
    {
        error = null;
        List<SocialRow> rows;
        try
        {
            rows = JsonSerializer.Deserialize<List<SocialRow>>(string.IsNullOrWhiteSpace(json) ? "[]" : json, SocialJson) ?? new();
        }
        catch (JsonException)
        {
            error = L("settings.err.socialJson");
            return "[]";
        }

        // Rows the admin left completely blank are simply dropped.
        rows = rows.Where(r => !(string.IsNullOrWhiteSpace(r.Url) && string.IsNullOrWhiteSpace(r.LabelEn) && string.IsNullOrWhiteSpace(r.Key))).ToList();
        if (rows.Count > MaxSocialLinks)
        {
            error = L("settings.err.socialMax").Replace("{0}", MaxSocialLinks.ToString(CultureInfo.InvariantCulture));
            return "[]";
        }

        var result = new List<SocialRow>();
        foreach (var r in rows)
        {
            var key = (r.Key ?? "").Trim().ToLowerInvariant();
            var url = SafeUrl.HttpOrNull(r.Url);
            var labelEn = (r.LabelEn ?? "").Trim();
            var labelBn = (r.LabelBn ?? "").Trim();
            if (!SocialKeyPattern.IsMatch(key)) { error = L("settings.err.socialKey"); return "[]"; }
            if (url == null || url.Length > 500) { error = L("settings.err.socialUrl"); return "[]"; }
            if (labelEn.Length == 0 || labelEn.Length > 50 || labelBn.Length > 50) { error = L("settings.err.socialLabel"); return "[]"; }
            result.Add(new SocialRow { Key = key, Url = url, LabelEn = labelEn, LabelBn = labelBn.Length == 0 ? labelEn : labelBn });
        }
        return JsonSerializer.Serialize(result, SocialJson);
    }
}
