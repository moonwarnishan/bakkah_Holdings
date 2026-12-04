using BakkahHolding.Application.Settings;

namespace BakkahHolding.Web.Services.SettingsCms;

public sealed record FieldSection(string TitleKey, IReadOnlyList<FieldSpec> Fields);

/// <summary>Definition of one generic settings screen (everything except Theme and Social, which have custom views).</summary>
public sealed record SettingsScreen(string Group, string Action, string TitleKey, string DescriptionKey, IReadOnlyList<FieldSection> Sections)
{
    public IEnumerable<FieldSpec> AllFields => Sections.SelectMany(s => s.Fields);

    /// <summary>Every setting key this screen may post (bilingual fields contribute both languages).</summary>
    public IEnumerable<string> PostedKeys => AllFields.SelectMany(f => f.Bilingual ? new[] { f.Key, f.BnKey } : new[] { f.Key });
}

/// <summary>The field layout of the generic settings screens.</summary>
public static class SettingsScreens
{
    private static readonly FieldOption[] Lang =
    {
        new("en", "settings.opt.en"), new("bn", "settings.opt.bn")
    };

    private static readonly FieldOption[] ThemeMode =
    {
        new("light", "settings.opt.light"), new("dark", "settings.opt.dark"), new("system", "settings.opt.system")
    };

    private static readonly FieldOption[] SymbolPosition =
    {
        new("before", "settings.opt.before"), new("after", "settings.opt.after")
    };

    private static readonly FieldOption[] Grouping =
    {
        new("international", "settings.opt.international"), new("lakhcrore", "settings.opt.lakhcrore")
    };

    private const string ImageAccept = ".png,.jpg,.jpeg,.webp,.svg";
    private const string IconAccept = ".ico,.png,.svg";

    public static readonly SettingsScreen Branding = new(
        SettingKeys.Groups.Branding, "Branding", "settings.branding.title", "settings.branding.desc", new[]
        {
            new FieldSection("settings.sec.identity", new[]
            {
                new FieldSpec(SettingKeys.Branding.SiteNameEn, "settings.f.siteName", Bilingual: true, Required: true, Max: 200),
                new FieldSpec(SettingKeys.Branding.TaglineEn, "settings.f.tagline", Bilingual: true, Max: 300),
                new FieldSpec(SettingKeys.Branding.WebsiteUrl, "settings.f.websiteUrl", FieldKind.Url, HintKey: "settings.f.websiteUrl.hint", Required: true, Placeholder: "https://")
            }),
            new FieldSection("settings.sec.logos", new[]
            {
                new FieldSpec(SettingKeys.Branding.LogoLight, "settings.f.logoLight", FieldKind.Image, HintKey: "settings.f.logo.hint", Required: true, Accept: ImageAccept),
                new FieldSpec(SettingKeys.Branding.LogoDark, "settings.f.logoDark", FieldKind.Image, HintKey: "settings.f.logoDark.hint", Accept: ImageAccept),
                new FieldSpec(SettingKeys.Branding.Favicon, "settings.f.favicon", FieldKind.Image, HintKey: "settings.f.favicon.hint", Accept: IconAccept)
            }),
            new FieldSection("settings.sec.hero", new[]
            {
                new FieldSpec(SettingKeys.Branding.HeroTitleEn, "settings.f.heroTitle", Bilingual: true, Max: 200),
                new FieldSpec(SettingKeys.Branding.HeroSubtitleEn, "settings.f.heroSubtitle", FieldKind.TextArea, Bilingual: true, Rows: 2, Max: 500),
                new FieldSpec(SettingKeys.Branding.HeroImage, "settings.f.heroImage", FieldKind.Image, HintKey: "settings.f.heroImage.hint", Accept: ImageAccept)
            })
        });

    public static readonly SettingsScreen Contact = new(
        SettingKeys.Groups.Contact, "Contact", "settings.contact.title", "settings.contact.desc", new[]
        {
            new FieldSection("settings.sec.contactDetails", new[]
            {
                new FieldSpec(SettingKeys.Contact.Phone, "settings.f.phone", FieldKind.Tel),
                new FieldSpec(SettingKeys.Contact.Email, "settings.f.email", FieldKind.Email),
                new FieldSpec(SettingKeys.Contact.WhatsApp, "settings.f.whatsapp", FieldKind.Tel, HintKey: "settings.f.whatsapp.hint"),
                new FieldSpec(SettingKeys.Contact.AddressEn, "settings.f.address", FieldKind.TextArea, Bilingual: true, Rows: 2, Max: 500),
                new FieldSpec(SettingKeys.Contact.City, "settings.f.city", Max: 100),
                new FieldSpec(SettingKeys.Contact.Postcode, "settings.f.postcode", Max: 20),
                new FieldSpec(SettingKeys.Contact.CountryCode, "settings.f.countryCode", Max: 6, Placeholder: "+880"),
                new FieldSpec(SettingKeys.Contact.OfficeHoursEn, "settings.f.hours", Bilingual: true, Max: 200)
            }),
            new FieldSection("settings.sec.map", new[]
            {
                new FieldSpec(SettingKeys.Contact.MapEmbedUrl, "settings.f.mapEmbed", FieldKind.Url, HintKey: "settings.f.mapEmbed.hint", Placeholder: "https://www.google.com/maps/embed?..."),
                new FieldSpec(SettingKeys.Contact.MapLatitude, "settings.f.lat", Placeholder: "23.7925"),
                new FieldSpec(SettingKeys.Contact.MapLongitude, "settings.f.lng", Placeholder: "90.4078")
            })
        });

    public static readonly SettingsScreen Footer = new(
        SettingKeys.Groups.Footer, "Footer", "settings.footer.title", "settings.footer.desc", new[]
        {
            new FieldSection("settings.sec.footerText", new[]
            {
                new FieldSpec(SettingKeys.Footer.AboutEn, "settings.f.footerAbout", FieldKind.TextArea, Bilingual: true, Rows: 4, Max: 1000),
                new FieldSpec(SettingKeys.Footer.CopyrightEn, "settings.f.copyright", Bilingual: true, HintKey: "settings.f.copyright.hint", Max: 300),
                new FieldSpec(SettingKeys.Footer.ShowNewsletter, "settings.f.showNewsletter", FieldKind.Switch)
            })
        });

    public static readonly SettingsScreen Seo = new(
        SettingKeys.Groups.Seo, "Seo", "settings.seo.title", "settings.seo.desc", new[]
        {
            new FieldSection("settings.sec.seoDefaults", new[]
            {
                new FieldSpec(SettingKeys.Seo.TitleEn, "settings.f.seoTitle", Bilingual: true, HintKey: "settings.f.seoTitle.hint", Max: 120),
                new FieldSpec(SettingKeys.Seo.DescriptionEn, "settings.f.seoDescription", FieldKind.TextArea, Bilingual: true, HintKey: "settings.f.seoDescription.hint", Rows: 3, Max: 320),
                new FieldSpec(SettingKeys.Seo.Keywords, "settings.f.keywords", HintKey: "settings.f.keywords.hint", Max: 500)
            }),
            new FieldSection("settings.sec.social", new[]
            {
                new FieldSpec(SettingKeys.Seo.OgImage, "settings.f.ogImage", FieldKind.Image, HintKey: "settings.f.ogImage.hint", Accept: ".png,.jpg,.jpeg,.webp"),
                new FieldSpec(SettingKeys.Seo.TwitterHandle, "settings.f.twitter", Placeholder: "@handle", Max: 16)
            })
        });

    public static readonly SettingsScreen Localization = new(
        SettingKeys.Groups.Localization, "Localization", "settings.localization.title", "settings.localization.desc", new[]
        {
            new FieldSection("settings.sec.language", new[]
            {
                new FieldSpec(SettingKeys.Localization.DefaultLanguage, "settings.f.defaultLanguage", FieldKind.Select, Options: Lang),
                new FieldSpec(SettingKeys.Localization.DarkModeEnabled, "settings.f.darkEnabled", FieldKind.Switch, HintKey: "settings.f.darkEnabled.hint"),
                new FieldSpec(SettingKeys.Localization.DefaultTheme, "settings.f.defaultTheme", FieldKind.Select, Options: ThemeMode, HintKey: "settings.f.defaultTheme.hint")
            }),
            new FieldSection("settings.sec.currency", new[]
            {
                new FieldSpec(SettingKeys.Localization.CurrencyCode, "settings.f.currencyCode", HintKey: "settings.f.currencyCode.hint", Required: true, Max: 3),
                new FieldSpec(SettingKeys.Localization.CurrencySymbol, "settings.f.currencySymbol", Max: 5),
                new FieldSpec(SettingKeys.Localization.CurrencyPosition, "settings.f.currencyPosition", FieldKind.Select, Options: SymbolPosition),
                new FieldSpec(SettingKeys.Localization.DigitGrouping, "settings.f.grouping", FieldKind.Select, Options: Grouping, HintKey: "settings.f.grouping.hint"),
                new FieldSpec(SettingKeys.Localization.CurrencyDecimals, "settings.f.decimals", FieldKind.Number)
            })
        });

    public static readonly SettingsScreen EmailBranding = new(
        SettingKeys.Groups.EmailBranding, "EmailBranding", "settings.email.title", "settings.email.desc", new[]
        {
            new FieldSection("settings.sec.emailSender", new[]
            {
                new FieldSpec(SettingKeys.EmailBranding.FromNameEn, "settings.f.fromName", Bilingual: true, Max: 100),
                new FieldSpec(SettingKeys.EmailBranding.SupportEmail, "settings.f.supportEmail", FieldKind.Email)
            }),
            new FieldSection("settings.sec.emailLook", new[]
            {
                new FieldSpec(SettingKeys.EmailBranding.HeaderColor, "settings.f.headerColor", FieldKind.Color, HintKey: "settings.f.headerColor.hint"),
                new FieldSpec(SettingKeys.EmailBranding.LogoUrl, "settings.f.emailLogo", FieldKind.Image, HintKey: "settings.f.emailLogo.hint", Accept: ".png,.jpg,.jpeg"),
                new FieldSpec(SettingKeys.EmailBranding.FooterEn, "settings.f.emailFooter", FieldKind.TextArea, Bilingual: true, Rows: 2, Max: 300)
            })
        });

    public static readonly IReadOnlyList<SettingsScreen> All = new[] { Branding, Contact, Footer, Seo, Localization, EmailBranding };
}
