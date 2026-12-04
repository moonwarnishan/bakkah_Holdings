using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Menus;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web;
using BakkahHolding.Web.Middleware;
using BakkahHolding.Web.Services.SettingsCms;

namespace BakkahHolding.Tests;

/// <summary>Module M3: settings validation, saving with audit, menus, formatting and the localization files.</summary>
public class SettingsCmsValidatorTests
{
    private static Dictionary<string, string> Run(string group, Dictionary<string, string?> posted, out Dictionary<string, string> errors) =>
        SettingsCmsValidator.Validate(group, posted, k => k, out errors);

    [Theory]
    [InlineData("#1A5F3C", true)]
    [InlineData("rgb(10, 20, 30)", true)]
    [InlineData("red; background:url(x)", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    public void Theme_colors_are_checked(string color, bool ok)
    {
        var token = ThemeTokens.All[0];
        Run(SettingKeys.Groups.Theme, new() { [SettingKeys.Theme.Light(token.Name)] = color }, out var errors);
        Assert.Equal(ok, errors.Count == 0);
    }

    [Fact]
    public void Theme_font_with_markup_is_rejected()
    {
        Run(SettingKeys.Groups.Theme, new() { [SettingKeys.Theme.FontFamily] = "Inter;}</style><script>" }, out var errors);
        Assert.Contains(SettingKeys.Theme.FontFamily, errors.Keys);
    }

    [Fact]
    public void Social_links_are_normalised_and_unsafe_urls_rejected()
    {
        var good = JsonSerializer.Serialize(new[] { new { key = "facebook", url = "https://facebook.com/x", labelEn = "Facebook", labelBn = "ফেসবুক" } });
        var normalised = SettingsCmsValidator.NormalizeSocialLinks(good, k => k, out var error);
        Assert.Null(error);
        Assert.Contains("facebook", normalised);

        var bad = JsonSerializer.Serialize(new[] { new { key = "x", url = "javascript:alert(1)", labelEn = "x", labelBn = "x" } });
        SettingsCmsValidator.NormalizeSocialLinks(bad, k => k, out var error2);
        Assert.NotNull(error2);
    }

    [Fact]
    public void Social_links_have_a_maximum()
    {
        var many = Enumerable.Range(0, SettingsCmsValidator.MaxSocialLinks + 1)
            .Select(i => new { key = "k" + i, url = "https://example.com/" + i, labelEn = "a", labelBn = "a" });
        SettingsCmsValidator.NormalizeSocialLinks(JsonSerializer.Serialize(many), k => k, out var error);
        Assert.NotNull(error);
    }

    [Fact]
    public void Dark_default_theme_requires_dark_mode()
    {
        Run(SettingKeys.Groups.Localization, new()
        {
            [SettingKeys.Localization.DarkModeEnabled] = "false",
            [SettingKeys.Localization.DefaultTheme] = "dark"
        }, out var errors);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Currency_code_is_upper_cased_and_decimals_limited()
    {
        var ok = Run(SettingKeys.Groups.Localization, new() { [SettingKeys.Localization.CurrencyCode] = "usd" }, out var errors);
        Assert.Empty(errors);
        Assert.Equal("USD", ok[SettingKeys.Localization.CurrencyCode]);

        Run(SettingKeys.Groups.Localization, new() { [SettingKeys.Localization.CurrencyDecimals] = "9" }, out var errors2);
        Assert.NotEmpty(errors2);
    }

    [Theory]
    [InlineData("/properties", true)]
    [InlineData("https://example.com/a", true)]
    [InlineData("//evil.example", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Local_path_or_http_url(string value, bool expected) =>
        Assert.Equal(expected, SettingsCmsValidator.IsLocalPathOrHttpUrl(value));

    [Theory]
    [InlineData("/about", true)]
    [InlineData("#top", true)]
    [InlineData("mailto:a@b.co", true)]
    [InlineData("https://example.com", true)]
    [InlineData("//evil.example", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("/a b", false)]
    [InlineData("/a\"onclick=\"x", false)]
    public void Menu_urls_are_safe(string url, bool expected) =>
        Assert.Equal(expected, MenuService.IsSafeMenuUrl(url));
}

public class SettingsCmsHelpersTests
{
    [Fact]
    public void Brand_asset_signatures_are_checked()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 };
        Assert.True(BrandAssetStorage.SignatureMatches(".png", png));
        Assert.False(BrandAssetStorage.SignatureMatches(".jpg", png));
        Assert.True(BrandAssetStorage.SignatureMatches(".svg", System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'></svg>")));
        Assert.False(BrandAssetStorage.SignatureMatches(".svg", System.Text.Encoding.UTF8.GetBytes("<svg><script>alert(1)</script></svg>")));
        Assert.False(BrandAssetStorage.SignatureMatches(".exe", png));
    }

    [Fact]
    public void Price_formatter_uses_grouping_and_language()
    {
        Assert.Equal("12.5 Lakh", PriceFormatter.Format(1_250_000m, "en", DigitGrouping.LakhCrore));
        Assert.Equal("1.25 Million", PriceFormatter.Format(1_250_000m, "en", DigitGrouping.International));
        Assert.Contains("লাখ", PriceFormatter.Format(1_250_000m, "bn", DigitGrouping.LakhCrore));
    }

    [Fact]
    public void Csp_policy_has_nonce_and_no_unsafe_script()
    {
        var site = SiteSettingsModelDefaults();
        var policy = ContentSecurityPolicyMiddleware.BuildPolicy("abc123", site, "auth.example.com");
        Assert.Contains("'nonce-abc123'", policy);
        Assert.Contains("https://auth.example.com", policy);
        Assert.DoesNotContain("script-src 'self' 'unsafe-inline'", policy);
        Assert.Contains("object-src 'none'", policy);
    }

    private static SiteSettingsModel SiteSettingsModelDefaults()
    {
        using var factory = new BakkahWebFactory();
        return factory.Services.GetRequiredService<ISiteSettings>().Current;
    }
}

public class SettingsCmsServiceTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public SettingsCmsServiceTests(BakkahWebFactory factory)
    {
        _factory = factory;
        factory.SeedAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task Save_updates_settings_invalidates_cache_and_writes_audit()
    {
        using var scope = _factory.Services.CreateScope();
        var cms = scope.ServiceProvider.GetRequiredService<ISettingsCmsService>();
        var site = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var result = await cms.SaveAsync(SettingKeys.Groups.Footer, new Dictionary<string, string?>
        {
            [SettingKeys.Footer.AboutEn] = "We help people find homes."
        });

        Assert.True(result.Success);
        Assert.Equal("We help people find homes.", (await site.GetAsync()).Footer.About.En);
        Assert.True(await db.AuditLogs.AnyAsync());
    }

    [Fact]
    public async Task Invalid_save_changes_nothing()
    {
        using var scope = _factory.Services.CreateScope();
        var cms = scope.ServiceProvider.GetRequiredService<ISettingsCmsService>();
        var site = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        var before = (await site.GetAsync()).Contact.Email;

        var result = await cms.SaveAsync(SettingKeys.Groups.Contact, new Dictionary<string, string?>
        {
            [SettingKeys.Contact.Email] = "not-an-email"
        });

        Assert.False(result.Success);
        Assert.Contains(SettingKeys.Contact.Email, result.Errors.Keys);
        Assert.Equal(before, (await site.GetAsync()).Contact.Email);
    }

    [Fact]
    public async Task Keys_of_other_groups_are_ignored()
    {
        using var scope = _factory.Services.CreateScope();
        var cms = scope.ServiceProvider.GetRequiredService<ISettingsCmsService>();
        var site = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        var before = (await site.GetAsync()).Branding.WebsiteUrl;

        await cms.SaveAsync(SettingKeys.Groups.Footer, new Dictionary<string, string?>
        {
            [SettingKeys.Branding.WebsiteUrl] = "https://evil.example"
        });

        Assert.Equal(before, (await site.GetAsync()).Branding.WebsiteUrl);
    }

    [Fact]
    public async Task Theme_reset_restores_defaults()
    {
        using var scope = _factory.Services.CreateScope();
        var cms = scope.ServiceProvider.GetRequiredService<ISettingsCmsService>();
        var token = ThemeTokens.All[0];
        var key = SettingKeys.Theme.Light(token.Name);

        var save = await cms.SaveAsync(SettingKeys.Groups.Theme, new Dictionary<string, string?> { [key] = "#123456" });
        Assert.True(save.Success);
        await cms.ResetThemeAsync();

        var values = await cms.GetAsync(SettingKeys.Groups.Theme);
        Assert.Equal(token.LightDefault, values[key]);
    }

    [Fact]
    public async Task Menu_crud_reorder_and_visibility()
    {
        using var scope = _factory.Services.CreateScope();
        var menus = scope.ServiceProvider.GetRequiredService<IMenuService>();

        var a = await menus.SaveAsync(new MenuItem { Location = MenuLocation.Footer, LabelEn = "A", LabelBn = "ক", Url = "/a" });
        var b = await menus.SaveAsync(new MenuItem { Location = MenuLocation.Footer, LabelEn = "B", LabelBn = "খ", Url = "/b" });
        var hidden = await menus.SaveAsync(new MenuItem { Location = MenuLocation.Footer, LabelEn = "Hidden", Url = "/h", IsActive = false });
        var auth = await menus.SaveAsync(new MenuItem { Location = MenuLocation.Footer, LabelEn = "Mine", Url = "/m", RequiresAuth = true });

        await Assert.ThrowsAsync<ArgumentException>(() =>
            menus.SaveAsync(new MenuItem { Location = MenuLocation.Footer, LabelEn = "Bad", Url = "javascript:alert(1)" }));

        await menus.ReorderAsync(MenuLocation.Footer, null, new[] { b.Id, a.Id });
        var guest = await menus.GetMenuAsync(MenuLocation.Footer, "bn", false, _ => false);
        var labels = guest.Select(n => n.Label).ToList();
        Assert.Equal("খ", labels[0]);
        Assert.Equal("ক", labels[1]);
        Assert.DoesNotContain("Hidden", labels);
        Assert.DoesNotContain("Mine", labels);

        var signedIn = await menus.GetMenuAsync(MenuLocation.Footer, "en", true, _ => false);
        Assert.Contains(signedIn, n => n.Label == "Mine");

        await menus.DeleteAsync(a.Id, "tester");
        var after = await menus.GetMenuAsync(MenuLocation.Footer, "en", false, _ => false);
        Assert.DoesNotContain(after, n => n.Id == a.Id);
        _ = hidden; _ = auth;
    }

    [Fact]
    public async Task Menus_allow_only_two_levels()
    {
        using var scope = _factory.Services.CreateScope();
        var menus = scope.ServiceProvider.GetRequiredService<IMenuService>();
        var top = await menus.SaveAsync(new MenuItem { Location = MenuLocation.Header, LabelEn = "Top", Url = "/t" });
        var child = await menus.SaveAsync(new MenuItem { Location = MenuLocation.Header, LabelEn = "Child", Url = "/c", ParentId = top.Id });
        await Assert.ThrowsAsync<ArgumentException>(() =>
            menus.SaveAsync(new MenuItem { Location = MenuLocation.Header, LabelEn = "Deep", Url = "/d", ParentId = child.Id }));
    }
}

public class SettingsCmsLocalizationFileTests
{
    private static Dictionary<string, string> Load(string lang) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "settings.json")))!;

    [Fact]
    public void English_and_bangla_have_identical_keys_and_no_empty_values()
    {
        var en = Load("en");
        var bn = Load("bn");
        Assert.NotEmpty(en);
        Assert.Empty(en.Keys.Except(bn.Keys));
        Assert.Empty(bn.Keys.Except(en.Keys));
        Assert.DoesNotContain(en.Values.Concat(bn.Values), string.IsNullOrWhiteSpace);
    }

    [Fact]
    public void Every_settings_key_used_in_source_exists()
    {
        var en = Load("en");
        var pattern = new System.Text.RegularExpressions.Regex("\"(settings\\.[A-Za-z0-9_.]+)\"");
        var missing = new SortedSet<string>();
        foreach (var dir in new[] { TestPaths.WebProject("Areas"), TestPaths.WebProject("Services"), TestPaths.WebProject("Views", "Shared"),
                     TestPaths.Src("BakkahHolding.Application", "Services", "SettingsCms"), TestPaths.Src("BakkahHolding.Infrastructure", "Services", "Menus") })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                         .Where(f => f.EndsWith(".cs") || f.EndsWith(".cshtml")))
            {
                foreach (System.Text.RegularExpressions.Match m in pattern.Matches(File.ReadAllText(file)))
                {
                    var key = m.Groups[1].Value;
                    if (key.EndsWith('.')) continue; // dynamic suffix
                    if (!en.ContainsKey(key)) missing.Add(key);
                }
            }
        }
        Assert.Empty(missing);
    }
}
