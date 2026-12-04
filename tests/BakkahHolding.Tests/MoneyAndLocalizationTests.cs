using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Services;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Common;
using BakkahHolding.Web.Localization;
using BakkahHolding.Web.ViewComponents;

namespace BakkahHolding.Tests;

public class MoneyFormatterTests
{
    [Theory]
    [InlineData(0, 0, "0")]
    [InlineData(999, 0, "999")]
    [InlineData(1000, 0, "1,000")]
    [InlineData(1234567, 0, "1,234,567")]
    [InlineData(1234.5, 2, "1,234.50")]
    [InlineData(-5000, 0, "-5,000")]
    public void International_grouping(decimal amount, int decimals, string expected)
        => Assert.Equal(expected, MoneyFormatter.FormatNumber(amount, DigitGrouping.International, decimals));

    [Theory]
    [InlineData(999, "999")]
    [InlineData(1000, "1,000")]
    [InlineData(100000, "1,00,000")]
    [InlineData(1234567, "12,34,567")]
    [InlineData(123456789, "12,34,56,789")]
    public void Lakh_crore_grouping(decimal amount, string expected)
        => Assert.Equal(expected, MoneyFormatter.FormatNumber(amount, DigitGrouping.LakhCrore, 0));

    [Fact]
    public void Bangla_digits_replace_latin_digits_only()
        => Assert.Equal("১২,৩৪,৫৬৭.৫০", MoneyFormatter.ToBanglaDigits("12,34,567.50"));

    [Fact]
    public void Rounds_away_from_zero()
        => Assert.Equal("3", MoneyFormatter.FormatNumber(2.5m, DigitGrouping.International, 0));
}

public class BilingualTests
{
    [Fact]
    public void Picks_bangla_when_available_and_falls_back_to_english()
    {
        Assert.Equal("বাংলা", Bilingual.Pick("bn", "English", "বাংলা"));
        Assert.Equal("English", Bilingual.Pick("bn", "English", null));
        Assert.Equal("English", Bilingual.Pick("bn", "English", "  "));
        Assert.Equal("English", Bilingual.Pick("en", "English", "বাংলা"));
        Assert.Equal("English", Bilingual.Pick(null, "English", "বাংলা"));
        Assert.Equal("বাংলা", Bilingual.Pick("bn-BD", "English", "বাংলা"));
    }

    [Fact]
    public void Entities_expose_localized_accessors()
    {
        var member = new BakkahHolding.Domain.Entities.TeamMember { NameEn = "A", NameBn = "ক", RoleEn = "R" };
        Assert.Equal("ক", member.Name("bn"));
        Assert.Equal("R", member.Role("bn")); // Bangla missing -> English
    }
}

public class LocalizationStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bk-i18n-" + Guid.NewGuid().ToString("N"));

    public LocalizationStoreTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "en"));
        Directory.CreateDirectory(Path.Combine(_root, "bn"));
        File.WriteAllText(Path.Combine(_root, "en", "shared.json"), "{\"a.hello\":\"Hello\",\"a.only\":\"English only\",\"a.fmt\":\"Page {0}\"}");
        File.WriteAllText(Path.Combine(_root, "bn", "shared.json"), "{\"a.hello\":\"হ্যালো\"}");
        File.WriteAllText(Path.Combine(_root, "en", "extra.json"), "{\"b.key\":\"Extra\"}");
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { /* ignore */ } }

    [Fact]
    public void Resolves_current_culture_then_english_then_key()
    {
        var store = new LocalizationStore(_root, NullLogger<LocalizationStore>.Instance);
        Assert.Equal("হ্যালো", store.Resolve("bn", "a.hello"));
        Assert.Equal("English only", store.Resolve("bn", "a.only"));
        Assert.Equal("a.missing", store.Resolve("bn", "a.missing"));
        Assert.Equal("Extra", store.Resolve("en", "b.key"));
    }

    [Fact]
    public void Request_localizer_uses_ui_culture_and_formats()
    {
        var store = new LocalizationStore(_root, NullLogger<LocalizationStore>.Instance);
        var localizer = new RequestLocalizer(store);
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en");
            Assert.Equal("Hello", localizer["a.hello"]);
            Assert.Equal("Page 3", localizer.Get("a.fmt", 3));
            Assert.False(localizer.IsBangla);

            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("bn");
            Assert.Equal("হ্যালো", localizer["a.hello"]);
            Assert.True(localizer.IsBangla);
            Assert.True(localizer.Exists("a.only"));
            Assert.False(localizer.Exists("nope"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void Shipped_shared_json_has_matching_english_and_bangla_keys()
    {
        var root = TestPaths.WebProject("Resources", "i18n");
        var en = ReadKeys(Path.Combine(root, "en", "shared.json"));
        var bn = ReadKeys(Path.Combine(root, "bn", "shared.json"));
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(bn));
        Assert.Empty(bn.Except(en));
    }

    [Fact]
    public void Every_shipped_module_file_exists_in_both_languages_and_is_valid_json()
    {
        var root = TestPaths.WebProject("Resources", "i18n");
        foreach (var file in Directory.GetFiles(Path.Combine(root, "en"), "*.json"))
        {
            var name = Path.GetFileName(file);
            Assert.True(File.Exists(Path.Combine(root, "bn", name)), "missing bn/" + name);
            ReadKeys(file);
            ReadKeys(Path.Combine(root, "bn", name));
        }
    }

    private static HashSet<string> ReadKeys(string path)
    {
        var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
        return dict.Keys.ToHashSet();
    }
}

public class ThemeStyleTests
{
    [Fact]
    public void Emits_light_dark_and_system_blocks_with_tokens()
    {
        var model = new SettingsDefaultsAccessor().Theme();
        var css = ThemeStyleViewComponent.BuildCss(model);
        Assert.Contains(":root{", css);
        Assert.Contains("[data-theme=\"dark\"]{", css);
        Assert.Contains("prefers-color-scheme:dark", css);
        Assert.Contains("--primary:#E11D2E;", css);
        Assert.Contains("--primary-dark:#B3121F;", css);
        Assert.Contains("--font-sans:", css);
    }

    [Fact]
    public void Unsafe_stored_values_fall_back_to_defaults()
    {
        var light = ThemeTokens.All.ToDictionary(t => t.Name, t => t.LightDefault);
        light["primary"] = "red;}body{display:none";
        var dark = ThemeTokens.All.ToDictionary(t => t.Name, t => t.DarkDefault);
        var css = ThemeStyleViewComponent.BuildCss(new ThemeSettings(light, dark, "x}</style><script>"));
        Assert.DoesNotContain("display:none", css);
        Assert.DoesNotContain("<script>", css);
        Assert.Contains("--primary:#E11D2E;", css);
    }

    private sealed class SettingsDefaultsAccessor
    {
        public ThemeSettings Theme() => new(
            ThemeTokens.All.ToDictionary(t => t.Name, t => t.LightDefault),
            ThemeTokens.All.ToDictionary(t => t.Name, t => t.DarkDefault),
            SettingsDefaults.ValueOf(SettingKeys.Theme.FontFamily)!);
    }
}
