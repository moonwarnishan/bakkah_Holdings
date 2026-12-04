using System.Globalization;
using System.Net;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Application.Services.SettingsCms;

/// <summary>
/// Brand facts for C# code (SEO, e-mails, sitemaps, schema.org) resolved from <see cref="ISiteSettings"/>, so no class
/// hardcodes the company name, contact details, site address or currency. When no settings instance is available
/// (a few legacy construction paths) the built-in <see cref="SettingsDefaults"/> are used.
/// </summary>
public static class SiteBrand
{
    /// <summary>"bn" when the current UI culture is Bangla, otherwise "en".</summary>
    public static string Language() =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en";

    public static string Name(SiteSettingsModel s, string? lang = null) => s.Branding.SiteName.Get(lang ?? Language());

    /// <summary>Website address without a trailing slash, e.g. "https://bakkahholdings.com".</summary>
    public static string BaseUrl(SiteSettingsModel s)
    {
        var url = s.Branding.WebsiteUrl;
        return string.IsNullOrWhiteSpace(url) ? SettingsDefaults.ValueOf(SettingKeys.Branding.WebsiteUrl)!.TrimEnd('/') : url.TrimEnd('/');
    }

    /// <summary>Absolute URL for a site-relative path; absolute http(s) URLs are returned unchanged.</summary>
    public static string Absolute(SiteSettingsModel s, string? pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return BaseUrl(s);
        if (pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return pathOrUrl;
        return BaseUrl(s) + (pathOrUrl.StartsWith('/') ? pathOrUrl : "/" + pathOrUrl);
    }

    /// <summary>Site address used by code that has no <see cref="ISiteSettings"/> at hand.</summary>
    public static string DefaultBaseUrl() => SettingsDefaults.ValueOf(SettingKeys.Branding.WebsiteUrl)!.TrimEnd('/');
}

/// <summary>What an e-mail needs from the e-mail branding settings.</summary>
public sealed record EmailBrandView(string Name, string BaseUrl, string HeaderColor, string SupportEmail, string Footer, string LogoUrl, string Lang)
{
    public static EmailBrandView From(ISiteSettings? settings, string? lang = null)
    {
        lang ??= SiteBrand.Language();
        if (settings != null)
        {
            var s = settings.Current;
            var name = s.EmailBranding.FromName.Get(lang);
            if (string.IsNullOrWhiteSpace(name)) name = SiteBrand.Name(s, lang);
            var logo = s.EmailBranding.LogoUrl;
            return new EmailBrandView(name, SiteBrand.BaseUrl(s), s.EmailBranding.HeaderColor, s.EmailBranding.SupportEmail,
                s.EmailBranding.Footer.Get(lang), string.IsNullOrWhiteSpace(logo) ? "" : SiteBrand.Absolute(s, logo), lang);
        }

        string D(string key) => SettingsDefaults.ValueOf(key) ?? "";
        return new EmailBrandView(
            Bilingual.Pick(lang, D(SettingKeys.EmailBranding.FromNameEn), D(SettingKeys.EmailBranding.FromNameBn)),
            SiteBrand.DefaultBaseUrl(), D(SettingKeys.EmailBranding.HeaderColor), D(SettingKeys.EmailBranding.SupportEmail),
            Bilingual.Pick(lang, D(SettingKeys.EmailBranding.FooterEn), D(SettingKeys.EmailBranding.FooterBn)), "", lang);
    }

    public string T(string en, string bn) => Bilingual.Pick(Lang, en, bn);
}

/// <summary>Shared HTML frame of every outgoing e-mail, styled from the admin e-mail branding settings.</summary>
public static class EmailLayout
{
    // Neutral e-mail greys: e-mail clients do not support CSS variables, so these are the only fixed colours.
    private const string Text = "#333333";
    private const string Muted = "#666666";
    private const string Faint = "#999999";
    private const string Line = "#e0e0e0";
    private const string Panel = "#ffffff";
    private const string OnBrand = "#ffffff";

    public static string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    /// <param name="bodyHtml">Trusted, already encoded HTML.</param>
    public static string Render(EmailBrandView b, string title, string bodyHtml, string? buttonUrl = null, string? buttonText = null)
    {
        var logo = string.IsNullOrWhiteSpace(b.LogoUrl)
            ? ""
            : $"<img src='{Encode(b.LogoUrl)}' alt='{Encode(b.Name)}' style='max-height:48px; margin-bottom:10px; display:block; margin-left:auto; margin-right:auto;' />";
        var button = string.IsNullOrWhiteSpace(buttonUrl) || string.IsNullOrWhiteSpace(buttonText)
            ? ""
            : $"<div style='text-align:center; margin:30px 0;'><a href='{Encode(buttonUrl)}' style='background:{b.HeaderColor}; color:{OnBrand}; padding:14px 30px; text-decoration:none; border-radius:999px; display:inline-block; font-weight:bold;'>{Encode(buttonText)}</a></div>";
        var footer = string.IsNullOrWhiteSpace(b.Footer) ? Encode(b.Name) : Encode(b.Footer);
        var support = string.IsNullOrWhiteSpace(b.SupportEmail) ? "" : $"<br>{Encode(b.SupportEmail)}";

        return $@"<!DOCTYPE html>
<html lang='{b.Lang}'>
<head><meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'></head>
<body style='font-family: ""Noto Sans Bengali"", Poppins, Arial, sans-serif; line-height:1.6; color:{Text}; max-width:600px; margin:0 auto; padding:20px;'>
    <div style='background:{b.HeaderColor}; padding:30px; text-align:center; border-radius:10px 10px 0 0;'>
        {logo}<h1 style='color:{OnBrand}; margin:0; font-size:24px;'>{Encode(b.Name)}</h1>
    </div>
    <div style='background:{Panel}; padding:30px; border:1px solid {Line}; border-top:none; border-radius:0 0 10px 10px;'>
        <h2 style='color:{b.HeaderColor}; margin-top:0;'>{Encode(title)}</h2>
        {bodyHtml}
        {button}
        <hr style='border:none; border-top:1px solid {Line}; margin:20px 0;'>
        <p style='color:{Faint}; font-size:12px; margin-bottom:0;'>{footer}{support}</p>
    </div>
</body>
</html>";
    }

    public static string Paragraph(string encodedText, bool muted = false) =>
        $"<p style='{(muted ? $"color:{Muted}; font-size:14px;" : "")}'>{encodedText}</p>";
}
