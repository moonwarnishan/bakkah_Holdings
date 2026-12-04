using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

/// <summary>Cached, strongly typed access to every site setting. See <see cref="ISiteSettings"/>.</summary>
public sealed class SiteSettings : ISiteSettings
{
    private const string CacheKey = "BakkahHolding:SiteSettings";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan FailureCacheDuration = TimeSpan.FromSeconds(5);

    private sealed record Snapshot(SiteSettingsModel Model, string? EncryptedStorePassword);

    private readonly IUnitOfWork _uow;
    private readonly IMemoryCache _cache;
    private readonly ISecretProtector _protector;
    private readonly ILogger<SiteSettings> _logger;

    public SiteSettings(IUnitOfWork uow, IMemoryCache cache, ISecretProtector protector, ILogger<SiteSettings> logger)
    {
        _uow = uow;
        _cache = cache;
        _protector = protector;
        _logger = logger;
    }

    public SiteSettingsModel Current
    {
        get
        {
            if (_cache.TryGetValue(CacheKey, out Snapshot? snap) && snap != null) return snap.Model;
            return LoadAsync(CancellationToken.None).GetAwaiter().GetResult().Model;
        }
    }

    public async Task<SiteSettingsModel> GetAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(CacheKey, out Snapshot? snap) && snap != null) return snap.Model;
        return (await LoadAsync(ct)).Model;
    }

    public void Invalidate() => _cache.Remove(CacheKey);

    public async Task<IReadOnlyDictionary<string, string>> GetGroupAsync(string group, CancellationToken ct = default)
    {
        var raw = await LoadRawAsync(ct);
        return SettingsDefaults.All
            .Where(d => d.Group == group)
            .ToDictionary(d => d.Key, d => SettingsDefaults.IsSecretKey(d.Key) ? "" : raw.GetValueOrDefault(d.Key, d.Value));
    }

    public async Task SaveAsync(IReadOnlyDictionary<string, string?> values, CancellationToken ct = default)
    {
        var toSave = new Dictionary<string, string>();
        foreach (var (key, value) in values)
        {
            if (!SettingsDefaults.IsKnownKey(key) || SettingsDefaults.IsSecretKey(key)) continue;
            var v = (value ?? string.Empty).Trim();
            Validate(key, v);
            toSave[key] = v;
        }
        if (toSave.Count == 0) return;
        await UpsertAsync(toSave);
    }

    public async Task SetSslCommerzStorePasswordAsync(string? plainPassword, CancellationToken ct = default)
    {
        var enc = string.IsNullOrEmpty(plainPassword) ? "" : _protector.Protect(plainPassword);
        await UpsertAsync(new Dictionary<string, string> { [SettingKeys.Payment.StorePasswordEncrypted] = enc });
    }

    public async Task<string?> GetSslCommerzStorePasswordAsync(CancellationToken ct = default)
    {
        if (!(_cache.TryGetValue(CacheKey, out Snapshot? snap) && snap != null)) snap = await LoadAsync(ct);
        return _protector.Unprotect(snap.EncryptedStorePassword);
    }

    public async Task EnsureDefaultsAsync(CancellationToken ct = default)
    {
        var existing = (await _uow.Settings.Query().IgnoreQueryFilters().Select(s => s.Key).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var added = false;
        foreach (var d in SettingsDefaults.All)
        {
            if (existing.Contains(d.Key)) continue;
            await _uow.Settings.AddAsync(new Setting { Key = d.Key, Value = d.Value, Group = d.Group });
            added = true;
        }
        if (added) await _uow.SaveChangesAsync();
        Invalidate();
    }

    // ---------------------------------------------------------------------------------------------

    private async Task UpsertAsync(Dictionary<string, string> toSave)
    {
        var keys = toSave.Keys.ToList();
        var rows = await _uow.Settings.Query().Where(s => keys.Contains(s.Key)).ToListAsync();
        foreach (var (key, value) in toSave)
        {
            var row = rows.FirstOrDefault(r => r.Key == key);
            if (row != null)
            {
                row.Value = value;
                await _uow.Settings.UpdateAsync(row);
            }
            else
            {
                await _uow.Settings.AddAsync(new Setting { Key = key, Value = value, Group = SettingsDefaults.GroupOf(key) });
            }
        }
        await _uow.SaveChangesAsync();
        Invalidate();
    }

    private async Task<Dictionary<string, string>> LoadRawAsync(CancellationToken ct)
    {
        var raw = SettingsDefaults.All.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);
        var rows = await _uow.Settings.Query().AsNoTracking().Select(s => new { s.Key, s.Value }).ToListAsync(ct);
        foreach (var r in rows)
        {
            // A row whose value is null/empty keeps the default only when the default is non-empty and the
            // key is not a free-text field the admin may legitimately clear. Empty always wins for text.
            if (raw.ContainsKey(r.Key) && r.Value != null) raw[r.Key] = r.Value;
        }
        return raw;
    }

    private async Task<Snapshot> LoadAsync(CancellationToken ct)
    {
        try
        {
            var raw = await LoadRawAsync(ct);
            var snap = new Snapshot(Build(raw), raw.GetValueOrDefault(SettingKeys.Payment.StorePasswordEncrypted));
            _cache.Set(CacheKey, snap, CacheDuration);
            return snap;
        }
        catch (Exception ex)
        {
            // Database not migrated/reachable yet: serve defaults briefly rather than failing every page.
            _logger.LogWarning(ex, "Site settings could not be loaded; using built-in defaults for a few seconds.");
            var raw = SettingsDefaults.All.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);
            var snap = new Snapshot(Build(raw), null);
            _cache.Set(CacheKey, snap, FailureCacheDuration);
            return snap;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Raw dictionary -> typed model
    // ---------------------------------------------------------------------------------------------

    private static SiteSettingsModel Build(Dictionary<string, string> r)
    {
        string S(string key) => r.GetValueOrDefault(key) ?? string.Empty;
        BilingualText T(string en, string bn) => new(S(en), S(bn));
        bool B(string key) => bool.TryParse(S(key), out var v) && v;
        decimal Dec(string key) => decimal.TryParse(S(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
        int I(string key) => int.TryParse(S(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
        List<int> Ints(string key) => S(key).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var n) ? n : -1).Where(n => n > 0).Distinct().OrderBy(n => n).ToList();

        var year = DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture);

        var branding = new BrandingSettings(
            T(SettingKeys.Branding.SiteNameEn, SettingKeys.Branding.SiteNameBn),
            T(SettingKeys.Branding.TaglineEn, SettingKeys.Branding.TaglineBn),
            S(SettingKeys.Branding.LogoLight), S(SettingKeys.Branding.LogoDark), S(SettingKeys.Branding.Favicon),
            S(SettingKeys.Branding.WebsiteUrl).TrimEnd('/'),
            T(SettingKeys.Branding.HeroTitleEn, SettingKeys.Branding.HeroTitleBn),
            T(SettingKeys.Branding.HeroSubtitleEn, SettingKeys.Branding.HeroSubtitleBn),
            S(SettingKeys.Branding.HeroImage));

        var contact = new ContactSettings(
            S(SettingKeys.Contact.Phone), S(SettingKeys.Contact.Email),
            T(SettingKeys.Contact.AddressEn, SettingKeys.Contact.AddressBn),
            S(SettingKeys.Contact.MapEmbedUrl), S(SettingKeys.Contact.MapLatitude), S(SettingKeys.Contact.MapLongitude),
            S(SettingKeys.Contact.WhatsApp), T(SettingKeys.Contact.OfficeHoursEn, SettingKeys.Contact.OfficeHoursBn),
            S(SettingKeys.Contact.City), S(SettingKeys.Contact.Postcode), S(SettingKeys.Contact.CountryCode));

        var footer = new FooterSettings(
            T(SettingKeys.Footer.AboutEn, SettingKeys.Footer.AboutBn),
            new BilingualText(S(SettingKeys.Footer.CopyrightEn).Replace("{year}", year), S(SettingKeys.Footer.CopyrightBn).Replace("{year}", year)),
            B(SettingKeys.Footer.ShowNewsletter));

        var seo = new SeoSettings(
            T(SettingKeys.Seo.TitleEn, SettingKeys.Seo.TitleBn),
            T(SettingKeys.Seo.DescriptionEn, SettingKeys.Seo.DescriptionBn),
            S(SettingKeys.Seo.Keywords), S(SettingKeys.Seo.OgImage), S(SettingKeys.Seo.TwitterHandle));

        var lang = S(SettingKeys.Localization.DefaultLanguage);
        var loc = new LocalizationSettings(lang == "bn" ? "bn" : "en", B(SettingKeys.Localization.DarkModeEnabled),
            S(SettingKeys.Localization.DefaultTheme) is "dark" or "system" ? S(SettingKeys.Localization.DefaultTheme) : "light");

        var currency = new CurrencySettings(
            S(SettingKeys.Localization.CurrencyCode).ToUpperInvariant(), S(SettingKeys.Localization.CurrencySymbol),
            !string.Equals(S(SettingKeys.Localization.CurrencyPosition), "after", StringComparison.OrdinalIgnoreCase),
            string.Equals(S(SettingKeys.Localization.DigitGrouping), "international", StringComparison.OrdinalIgnoreCase)
                ? DigitGrouping.International : DigitGrouping.LakhCrore,
            Math.Clamp(I(SettingKeys.Localization.CurrencyDecimals), 0, 4));

        var light = new Dictionary<string, string>();
        var dark = new Dictionary<string, string>();
        foreach (var t in ThemeTokens.All)
        {
            var lv = S(SettingKeys.Theme.Light(t.Name));
            var dv = S(SettingKeys.Theme.Dark(t.Name));
            light[t.Name] = ThemeTokens.IsSafeColor(lv) ? lv.Trim() : t.LightDefault;
            dark[t.Name] = ThemeTokens.IsSafeColor(dv) ? dv.Trim() : t.DarkDefault;
        }
        var font = S(SettingKeys.Theme.FontFamily);
        var theme = new ThemeSettings(light, dark, ThemeTokens.IsSafeFontFamily(font) ? font : SettingsDefaults.ValueOf(SettingKeys.Theme.FontFamily)!);

        var bank = new BankTransferSettings(
            B(SettingKeys.Payment.BankEnabled), S(SettingKeys.Payment.BankName), S(SettingKeys.Payment.BankAccountName),
            S(SettingKeys.Payment.BankAccountNumber), S(SettingKeys.Payment.BankBranch), S(SettingKeys.Payment.BankRouting),
            S(SettingKeys.Payment.BankSwift), T(SettingKeys.Payment.BankInstructionsEn, SettingKeys.Payment.BankInstructionsBn));

        var payment = new PaymentSettings(
            B(SettingKeys.Payment.GatewayEnabled), S(SettingKeys.Payment.StoreId).Trim(),
            !string.IsNullOrEmpty(S(SettingKeys.Payment.StorePasswordEncrypted)),
            string.Equals(S(SettingKeys.Payment.Mode), "live", StringComparison.OrdinalIgnoreCase),
            Dec(SettingKeys.Payment.MaxGatewayAmount), Dec(SettingKeys.Payment.MinGatewayAmount),
            Math.Max(5, I(SettingKeys.Payment.PaymentExpiryMinutes)),
            bank,
            Math.Clamp(Dec(SettingKeys.Payment.DepositPercent), 0, 100), Math.Max(0, I(SettingKeys.Payment.ReservationHoldHours)),
            Math.Max(0, Dec(SettingKeys.Payment.LateFeeFixed)), Math.Clamp(Dec(SettingKeys.Payment.LateFeePercent), 0, 100),
            Math.Max(0, I(SettingKeys.Payment.GraceDays)),
            Ints(SettingKeys.Payment.ReminderDays), Ints(SettingKeys.Payment.EmiTenures), B(SettingKeys.Payment.GatewayEmiEnabled));

        var emailBranding = new EmailBrandingSettings(
            T(SettingKeys.EmailBranding.FromNameEn, SettingKeys.EmailBranding.FromNameBn), S(SettingKeys.EmailBranding.SupportEmail),
            ThemeTokens.IsSafeColor(S(SettingKeys.EmailBranding.HeaderColor)) ? S(SettingKeys.EmailBranding.HeaderColor) : "#E11D2E",
            S(SettingKeys.EmailBranding.LogoUrl), T(SettingKeys.EmailBranding.FooterEn, SettingKeys.EmailBranding.FooterBn));

        return new SiteSettingsModel(branding, contact, ParseSocial(S(SettingKeys.Social.Links)), footer, seo, loc, currency, theme, payment, emailBranding);
    }

    private static IReadOnlyList<SocialLink> ParseSocial(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<SocialLink>();
        try
        {
            var items = JsonSerializer.Deserialize<List<SocialLinkDto>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (items ?? new())
                .Where(i => !string.IsNullOrWhiteSpace(i.Url) && Common.SafeUrl.HttpOrNull(i.Url) != null)
                .Select(i => new SocialLink((i.Key ?? "link").ToLowerInvariant(), i.Url!.Trim(), i.LabelEn ?? i.Key ?? "", i.LabelBn ?? i.LabelEn ?? i.Key ?? ""))
                .ToList();
        }
        catch (JsonException)
        {
            return Array.Empty<SocialLink>();
        }
    }

    private sealed class SocialLinkDto
    {
        public string? Key { get; set; }
        public string? Url { get; set; }
        public string? LabelEn { get; set; }
        public string? LabelBn { get; set; }
    }

    private static void Validate(string key, string v)
    {
        void Fail(string why) => throw new ArgumentException($"Invalid value for setting '{key}': {why}", nameof(key));

        if (key.StartsWith("theme.light.", StringComparison.Ordinal) || key.StartsWith("theme.dark.", StringComparison.Ordinal)
            || key == SettingKeys.EmailBranding.HeaderColor)
        {
            if (v.Length > 0 && !ThemeTokens.IsSafeColor(v)) Fail("not a valid color (use #hex, rgb() or hsl())");
            return;
        }

        switch (key)
        {
            case SettingKeys.Theme.FontFamily:
                if (v.Length > 0 && !ThemeTokens.IsSafeFontFamily(v)) Fail("contains characters that are not allowed in a font family");
                break;
            case SettingKeys.Payment.Mode:
                if (v is not ("sandbox" or "live")) Fail("must be sandbox or live");
                break;
            case SettingKeys.Localization.CurrencyPosition:
                if (v is not ("before" or "after")) Fail("must be before or after");
                break;
            case SettingKeys.Localization.DigitGrouping:
                if (v is not ("international" or "lakhcrore")) Fail("must be international or lakhcrore");
                break;
            case SettingKeys.Localization.DefaultTheme:
                if (v is not ("light" or "dark" or "system")) Fail("must be light, dark or system");
                break;
            case SettingKeys.Localization.DefaultLanguage:
                if (v is not ("en" or "bn")) Fail("must be en or bn");
                break;
            case SettingKeys.Payment.DepositPercent:
            case SettingKeys.Payment.LateFeePercent:
                if (!decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var pct) || pct < 0 || pct > 100) Fail("must be a number from 0 to 100");
                break;
            case SettingKeys.Payment.LateFeeFixed:
            case SettingKeys.Payment.MaxGatewayAmount:
            case SettingKeys.Payment.MinGatewayAmount:
                if (!decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var amt) || amt < 0) Fail("must be a number of 0 or more");
                break;
            case SettingKeys.Payment.GraceDays:
            case SettingKeys.Payment.ReservationHoldHours:
            case SettingKeys.Payment.PaymentExpiryMinutes:
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 0) Fail("must be a whole number of 0 or more");
                break;
            case SettingKeys.Localization.CurrencyDecimals:
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dec) || dec < 0 || dec > 4) Fail("must be 0 to 4");
                break;
            case SettingKeys.Payment.ReminderDays:
            case SettingKeys.Payment.EmiTenures:
                if (v.Length > 0 && v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(x => !int.TryParse(x, out var k) || k <= 0 || k > 600))
                    Fail("must be a comma separated list of positive whole numbers");
                break;
            case SettingKeys.Social.Links:
                try { JsonSerializer.Deserialize<List<SocialLinkDto>>(v.Length == 0 ? "[]" : v); }
                catch (JsonException) { Fail("must be a JSON array"); }
                break;
        }
    }
}
