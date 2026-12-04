using BakkahHolding.Domain.Common;

namespace BakkahHolding.Application.Settings;

/// <summary>An English + Bangla text pair. <see cref="Get"/> falls back to English when Bangla is empty.</summary>
public sealed record BilingualText(string En, string Bn)
{
    public static readonly BilingualText Empty = new("", "");
    public string Get(string? lang) => Bilingual.Pick(lang, En, Bn);
    public override string ToString() => En;
}

public sealed record SocialLink(string Key, string Url, string LabelEn, string LabelBn)
{
    public string Label(string? lang) => Bilingual.Pick(lang, LabelEn, LabelBn);
}

public sealed record BrandingSettings(
    BilingualText SiteName, BilingualText Tagline, string LogoLight, string LogoDark, string Favicon,
    string WebsiteUrl, BilingualText HeroTitle, BilingualText HeroSubtitle, string HeroImage);

public sealed record ContactSettings(
    string Phone, string Email, BilingualText Address, string MapEmbedUrl, string MapLatitude, string MapLongitude,
    string WhatsApp, BilingualText OfficeHours, string City = "", string Postcode = "", string CountryCode = "")
{
    /// <summary>Digits only, for wa.me links.</summary>
    public string WhatsAppDigits => new string(WhatsApp.Where(char.IsDigit).ToArray());
    /// <summary>Phone suitable for a tel: link.</summary>
    public string PhoneDigits => new string(Phone.Where(c => char.IsDigit(c) || c == '+').ToArray());
}

public sealed record FooterSettings(BilingualText About, BilingualText Copyright, bool ShowNewsletter);

public sealed record SeoSettings(
    BilingualText Title, BilingualText Description, string Keywords, string OgImage, string TwitterHandle);

public enum DigitGrouping { International, LakhCrore }

public sealed record CurrencySettings(string Code, string Symbol, bool SymbolBefore, DigitGrouping Grouping, int Decimals);

public sealed record LocalizationSettings(string DefaultLanguage, bool DarkModeEnabled, string DefaultTheme);

public sealed record ThemeSettings(
    IReadOnlyDictionary<string, string> Light, IReadOnlyDictionary<string, string> Dark, string FontFamily);

public sealed record BankTransferSettings(
    bool Enabled, string BankName, string AccountName, string AccountNumber, string Branch, string Routing,
    string Swift, BilingualText Instructions);

public sealed record PaymentSettings(
    bool GatewayEnabled, string StoreId, bool HasStorePassword, bool IsLive,
    decimal MaxGatewayAmount, decimal MinGatewayAmount, int PaymentExpiryMinutes,
    BankTransferSettings Bank,
    decimal DepositPercent, int ReservationHoldHours,
    decimal LateFeeFixed, decimal LateFeePercent, int GraceDays,
    IReadOnlyList<int> ReminderDays, IReadOnlyList<int> EmiTenures, bool GatewayEmiEnabled)
{
    public string GatewayMode => IsLive ? "live" : "sandbox";
    /// <summary>The store password is deliberately NOT part of this model.</summary>
    public bool GatewayConfigured => GatewayEnabled && !string.IsNullOrWhiteSpace(StoreId) && HasStorePassword;
}

public sealed record EmailBrandingSettings(
    BilingualText FromName, string SupportEmail, string HeaderColor, string LogoUrl, BilingualText Footer);

/// <summary>Immutable snapshot of all site configuration (cached; rebuilt after every save).</summary>
public sealed record SiteSettingsModel(
    BrandingSettings Branding,
    ContactSettings Contact,
    IReadOnlyList<SocialLink> Social,
    FooterSettings Footer,
    SeoSettings Seo,
    LocalizationSettings Localization,
    CurrencySettings Currency,
    ThemeSettings Theme,
    PaymentSettings Payment,
    EmailBrandingSettings EmailBranding)
{
    public string SiteName(string? lang) => Branding.SiteName.Get(lang);
}
