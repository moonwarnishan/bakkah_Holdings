namespace BakkahHolding.Application.Settings;

public sealed record SettingDefault(string Key, string Value, string Group);

/// <summary>
/// The ONE place default site configuration lives (Bakkah values). Used by the seeder to insert missing
/// rows and by ISiteSettings as the fallback when a row is absent. Sensitive keys have no default value.
/// Money-rule defaults are intentionally 0 / empty: the business sets them in Admin > Settings.
/// </summary>
public static class SettingsDefaults
{
    public static readonly IReadOnlyList<SettingDefault> All = Build();

    private static readonly Dictionary<string, SettingDefault> ByKey = All.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public static bool IsKnownKey(string key) => ByKey.ContainsKey(key);

    public static string? ValueOf(string key) => ByKey.TryGetValue(key, out var d) ? d.Value : null;

    public static string? GroupOf(string key) => ByKey.TryGetValue(key, out var d) ? d.Group : null;

    /// <summary>Keys whose value must never be returned to a browser or written to logs/audit.</summary>
    public static bool IsSecretKey(string key) => key == SettingKeys.Payment.StorePasswordEncrypted;

    private static List<SettingDefault> Build()
    {
        var l = new List<SettingDefault>();
        void A(string group, string key, string value) => l.Add(new SettingDefault(key, value, group));

        var b = SettingKeys.Groups.Branding;
        A(b, SettingKeys.Branding.SiteNameEn, "Bakkah Holding Ltd");
        A(b, SettingKeys.Branding.SiteNameBn, "বাক্কাহ হোল্ডিং লিমিটেড");
        A(b, SettingKeys.Branding.TaglineEn, "Your trusted real estate partner");
        A(b, SettingKeys.Branding.TaglineBn, "আপনার বিশ্বস্ত রিয়েল এস্টেট সঙ্গী");
        A(b, SettingKeys.Branding.LogoLight, "/images/brand/bakkah-logo-light.svg");
        A(b, SettingKeys.Branding.LogoDark, "/images/brand/bakkah-logo-dark.svg");
        A(b, SettingKeys.Branding.Favicon, "/favicon.ico");
        A(b, SettingKeys.Branding.WebsiteUrl, "https://bakkahholdings.com");
        A(b, SettingKeys.Branding.HeroTitleEn, "Find a place you will love to call home");
        A(b, SettingKeys.Branding.HeroTitleBn, "এমন একটি ঠিকানা খুঁজুন যাকে আপনি নিজের ঘর বলতে ভালোবাসবেন");
        A(b, SettingKeys.Branding.HeroSubtitleEn, "Properties, services and rentals, all from Bakkah Holding Ltd.");
        A(b, SettingKeys.Branding.HeroSubtitleBn, "প্রপার্টি, সেবা ও ভাড়া, সবই বাক্কাহ হোল্ডিং লিমিটেড থেকে।");
        A(b, SettingKeys.Branding.HeroImage, "");

        var c = SettingKeys.Groups.Contact;
        A(c, SettingKeys.Contact.Phone, "");
        A(c, SettingKeys.Contact.Email, "info@bakkahholdings.com");
        A(c, SettingKeys.Contact.AddressEn, "Bakkah Tower, Erectors House 11th Floor, 18 Kemal Ataturk Avenue, Banani C/A, Dhaka-1213");
        A(c, SettingKeys.Contact.AddressBn, "বাক্কাহ টাওয়ার, ইরেক্টরস হাউজ ১১তম তলা, ১৮ কামাল আতাতুর্ক এভিনিউ, বনানী বা/এ, ঢাকা-১২১৩");
        A(c, SettingKeys.Contact.MapEmbedUrl, "");
        A(c, SettingKeys.Contact.MapLatitude, "");
        A(c, SettingKeys.Contact.MapLongitude, "");
        A(c, SettingKeys.Contact.WhatsApp, "");
        A(c, SettingKeys.Contact.City, "Dhaka");
        A(c, SettingKeys.Contact.Postcode, "1213");
        A(c, SettingKeys.Contact.CountryCode, "+880");
        A(c, SettingKeys.Contact.OfficeHoursEn, "");
        A(c, SettingKeys.Contact.OfficeHoursBn, "");

        A(SettingKeys.Groups.Social, SettingKeys.Social.Links, "[]");

        var f = SettingKeys.Groups.Footer;
        A(f, SettingKeys.Footer.AboutEn, "Bakkah Holding Ltd develops, owns and manages real estate, and offers the services that keep your home running.");
        A(f, SettingKeys.Footer.AboutBn, "বাক্কাহ হোল্ডিং লিমিটেড রিয়েল এস্টেট উন্নয়ন, মালিকানা ও ব্যবস্থাপনা করে এবং আপনার বাড়ি সচল রাখার সেবা দেয়।");
        A(f, SettingKeys.Footer.CopyrightEn, "© {year} Bakkah Holding Ltd. All rights reserved.");
        A(f, SettingKeys.Footer.CopyrightBn, "© {year} বাক্কাহ হোল্ডিং লিমিটেড। সর্বস্বত্ব সংরক্ষিত।");
        A(f, SettingKeys.Footer.ShowNewsletter, "true");

        var s = SettingKeys.Groups.Seo;
        A(s, SettingKeys.Seo.TitleEn, "Bakkah Holding Ltd | Real Estate in Bangladesh");
        A(s, SettingKeys.Seo.TitleBn, "বাক্কাহ হোল্ডিং লিমিটেড | বাংলাদেশের রিয়েল এস্টেট");
        A(s, SettingKeys.Seo.DescriptionEn, "Bakkah Holding Ltd offers properties for sale and rent, home services and property management in Dhaka, Bangladesh.");
        A(s, SettingKeys.Seo.DescriptionBn, "বাক্কাহ হোল্ডিং লিমিটেড ঢাকায় বিক্রয় ও ভাড়ার প্রপার্টি, গৃহসেবা এবং প্রপার্টি ব্যবস্থাপনা দেয়।");
        A(s, SettingKeys.Seo.Keywords, "Bakkah Holding, real estate Bangladesh, property Dhaka, apartments, rent, home services");
        A(s, SettingKeys.Seo.OgImage, "");
        A(s, SettingKeys.Seo.TwitterHandle, "");

        var lo = SettingKeys.Groups.Localization;
        A(lo, SettingKeys.Localization.DefaultLanguage, "en");
        A(lo, SettingKeys.Localization.DarkModeEnabled, "true");
        A(lo, SettingKeys.Localization.DefaultTheme, "light");
        A(lo, SettingKeys.Localization.CurrencyCode, "BDT");
        A(lo, SettingKeys.Localization.CurrencySymbol, "৳");
        A(lo, SettingKeys.Localization.CurrencyPosition, "before");
        A(lo, SettingKeys.Localization.DigitGrouping, "lakhcrore");
        A(lo, SettingKeys.Localization.CurrencyDecimals, "0");

        var t = SettingKeys.Groups.Theme;
        foreach (var token in ThemeTokens.All)
        {
            A(t, SettingKeys.Theme.Light(token.Name), token.LightDefault);
            A(t, SettingKeys.Theme.Dark(token.Name), token.DarkDefault);
        }
        A(t, SettingKeys.Theme.FontFamily, "Poppins, system-ui, -apple-system, 'Segoe UI', Roboto, 'Noto Sans Bengali', sans-serif");

        var p = SettingKeys.Groups.Payment;
        A(p, SettingKeys.Payment.GatewayEnabled, "false");
        A(p, SettingKeys.Payment.StoreId, "");
        A(p, SettingKeys.Payment.StorePasswordEncrypted, "");
        A(p, SettingKeys.Payment.Mode, "sandbox");
        A(p, SettingKeys.Payment.MaxGatewayAmount, "500000");
        A(p, SettingKeys.Payment.MinGatewayAmount, "10");
        A(p, SettingKeys.Payment.PaymentExpiryMinutes, "30");
        A(p, SettingKeys.Payment.BankEnabled, "true");
        A(p, SettingKeys.Payment.BankName, "");
        A(p, SettingKeys.Payment.BankAccountName, "Bakkah Holding Ltd");
        A(p, SettingKeys.Payment.BankAccountNumber, "");
        A(p, SettingKeys.Payment.BankBranch, "");
        A(p, SettingKeys.Payment.BankRouting, "");
        A(p, SettingKeys.Payment.BankSwift, "");
        A(p, SettingKeys.Payment.BankInstructionsEn, "Transfer the amount to the account above and submit the transfer reference. We confirm it within one working day.");
        A(p, SettingKeys.Payment.BankInstructionsBn, "উপরের অ্যাকাউন্টে টাকা পাঠিয়ে ট্রান্সফারের রেফারেন্স জমা দিন। আমরা এক কার্যদিবসের মধ্যে নিশ্চিত করব।");
        A(p, SettingKeys.Payment.DepositPercent, "0");
        A(p, SettingKeys.Payment.ReservationHoldHours, "24");
        A(p, SettingKeys.Payment.LateFeeFixed, "0");
        A(p, SettingKeys.Payment.LateFeePercent, "0");
        A(p, SettingKeys.Payment.GraceDays, "0");
        A(p, SettingKeys.Payment.ReminderDays, "");
        A(p, SettingKeys.Payment.EmiTenures, "");
        A(p, SettingKeys.Payment.GatewayEmiEnabled, "false");

        var e = SettingKeys.Groups.EmailBranding;
        A(e, SettingKeys.EmailBranding.FromNameEn, "Bakkah Holding Ltd");
        A(e, SettingKeys.EmailBranding.FromNameBn, "বাক্কাহ হোল্ডিং লিমিটেড");
        A(e, SettingKeys.EmailBranding.SupportEmail, "info@bakkahholdings.com");
        A(e, SettingKeys.EmailBranding.HeaderColor, "#E11D2E");
        A(e, SettingKeys.EmailBranding.LogoUrl, "");
        A(e, SettingKeys.EmailBranding.FooterEn, "Bakkah Holding Ltd, Banani, Dhaka-1213");
        A(e, SettingKeys.EmailBranding.FooterBn, "বাক্কাহ হোল্ডিং লিমিটেড, বনানী, ঢাকা-১২১৩");

        return l;
    }
}
