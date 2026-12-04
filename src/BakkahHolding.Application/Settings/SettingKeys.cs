namespace BakkahHolding.Application.Settings;

/// <summary>
/// Keys of the Setting table that ISiteSettings owns. Every key has a default in <see cref="SettingsDefaults"/>.
/// Bilingual keys end in ".en" / ".bn". Groups (Setting.Group) match the admin settings screens.
/// </summary>
public static class SettingKeys
{
    public static class Groups
    {
        public const string Branding = "branding";
        public const string Theme = "theme";
        public const string Contact = "contact";
        public const string Social = "social";
        public const string Footer = "footer";
        public const string Seo = "seo";
        public const string Localization = "localization";
        public const string Payment = "payment";
        public const string EmailBranding = "emailbranding";
    }

    public static class Branding
    {
        public const string SiteNameEn = "branding.siteName.en";
        public const string SiteNameBn = "branding.siteName.bn";
        public const string TaglineEn = "branding.tagline.en";
        public const string TaglineBn = "branding.tagline.bn";
        public const string LogoLight = "branding.logo.light";
        public const string LogoDark = "branding.logo.dark";
        public const string Favicon = "branding.favicon";
        public const string WebsiteUrl = "branding.websiteUrl";
        public const string HeroTitleEn = "branding.hero.title.en";
        public const string HeroTitleBn = "branding.hero.title.bn";
        public const string HeroSubtitleEn = "branding.hero.subtitle.en";
        public const string HeroSubtitleBn = "branding.hero.subtitle.bn";
        public const string HeroImage = "branding.hero.image";
    }

    public static class Contact
    {
        public const string Phone = "contact.phone";
        public const string Email = "contact.email";
        public const string AddressEn = "contact.address.en";
        public const string AddressBn = "contact.address.bn";
        public const string MapEmbedUrl = "contact.map.embedUrl";
        public const string MapLatitude = "contact.map.lat";
        public const string MapLongitude = "contact.map.lng";
        public const string WhatsApp = "contact.whatsapp";
        public const string City = "contact.city";
        public const string Postcode = "contact.postcode";
        public const string CountryCode = "contact.countryCode";
        public const string OfficeHoursEn = "contact.hours.en";
        public const string OfficeHoursBn = "contact.hours.bn";
    }

    public static class Social
    {
        /// <summary>JSON array: [{"key":"facebook","url":"https://...","labelEn":"Facebook","labelBn":"ফেসবুক"}]</summary>
        public const string Links = "social.links";
    }

    public static class Footer
    {
        public const string AboutEn = "footer.about.en";
        public const string AboutBn = "footer.about.bn";
        /// <summary>May contain {year}.</summary>
        public const string CopyrightEn = "footer.copyright.en";
        public const string CopyrightBn = "footer.copyright.bn";
        public const string ShowNewsletter = "footer.showNewsletter";
    }

    public static class Seo
    {
        public const string TitleEn = "seo.title.en";
        public const string TitleBn = "seo.title.bn";
        public const string DescriptionEn = "seo.description.en";
        public const string DescriptionBn = "seo.description.bn";
        public const string Keywords = "seo.keywords";
        public const string OgImage = "seo.ogImage";
        public const string TwitterHandle = "seo.twitterHandle";
    }

    public static class Localization
    {
        public const string DefaultLanguage = "localization.defaultLanguage";
        public const string DarkModeEnabled = "localization.darkMode.enabled";
        /// <summary>light | dark | system</summary>
        public const string DefaultTheme = "localization.defaultTheme";
        public const string CurrencyCode = "currency.code";
        public const string CurrencySymbol = "currency.symbol";
        /// <summary>before | after</summary>
        public const string CurrencyPosition = "currency.position";
        /// <summary>international | lakhcrore</summary>
        public const string DigitGrouping = "currency.grouping";
        public const string CurrencyDecimals = "currency.decimals";
    }

    public static class Theme
    {
        public static string Light(string token) => "theme.light." + token;
        public static string Dark(string token) => "theme.dark." + token;
        public const string FontFamily = "theme.fontFamily";
    }

    public static class Payment
    {
        public const string GatewayEnabled = "payment.sslcommerz.enabled";
        public const string StoreId = "payment.sslcommerz.storeId";
        /// <summary>Encrypted with ASP.NET Data Protection. Never returned to the client or logged.</summary>
        public const string StorePasswordEncrypted = "payment.sslcommerz.storePassword.enc";
        /// <summary>sandbox | live</summary>
        public const string Mode = "payment.sslcommerz.mode";
        public const string MaxGatewayAmount = "payment.maxGatewayAmount";
        public const string MinGatewayAmount = "payment.minGatewayAmount";
        public const string PaymentExpiryMinutes = "payment.expiryMinutes";

        public const string BankEnabled = "payment.bank.enabled";
        public const string BankName = "payment.bank.name";
        public const string BankAccountName = "payment.bank.accountName";
        public const string BankAccountNumber = "payment.bank.accountNumber";
        public const string BankBranch = "payment.bank.branch";
        public const string BankRouting = "payment.bank.routing";
        public const string BankSwift = "payment.bank.swift";
        public const string BankInstructionsEn = "payment.bank.instructions.en";
        public const string BankInstructionsBn = "payment.bank.instructions.bn";

        public const string DepositPercent = "payment.depositPercent";
        public const string ReservationHoldHours = "payment.reservationHoldHours";
        public const string LateFeeFixed = "payment.lateFee.fixed";
        public const string LateFeePercent = "payment.lateFee.percent";
        public const string GraceDays = "payment.graceDays";
        /// <summary>Comma separated days before due date, e.g. "7,3,1".</summary>
        public const string ReminderDays = "payment.reminderDays";
        /// <summary>Comma separated months, e.g. "6,12,24". Empty = installments disabled.</summary>
        public const string EmiTenures = "payment.emiTenures";
        public const string GatewayEmiEnabled = "payment.gatewayEmi.enabled";
    }

    public static class EmailBranding
    {
        public const string FromNameEn = "emailbranding.fromName.en";
        public const string FromNameBn = "emailbranding.fromName.bn";
        public const string SupportEmail = "emailbranding.supportEmail";
        public const string HeaderColor = "emailbranding.headerColor";
        public const string LogoUrl = "emailbranding.logoUrl";
        public const string FooterEn = "emailbranding.footer.en";
        public const string FooterBn = "emailbranding.footer.bn";
    }
}
