using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Localization;

namespace BakkahHolding.Tests;

/// <summary>T1: ISiteSettings caching and invalidation (shared singleton cache, per-save invalidation).</summary>
public class T1SiteSettingsCacheTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public T1SiteSettingsCacheTests(BakkahWebFactory factory)
    {
        _factory = factory;
        _factory.SeedAsync().GetAwaiter().GetResult();
    }

    private ISiteSettings Settings(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<ISiteSettings>();

    [Fact]
    public async Task Repeated_reads_return_the_cached_snapshot_across_scopes()
    {
        using var a = _factory.Services.CreateScope();
        using var b = _factory.Services.CreateScope();
        Settings(a).Invalidate();

        var first = await Settings(a).GetAsync();
        var second = await Settings(b).GetAsync();

        Assert.Same(first, second);
        Assert.Same(first, Settings(a).Current);
    }

    [Fact]
    public async Task Invalidate_forces_a_reload_from_the_database()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = Settings(scope);
        var before = await settings.GetAsync();

        settings.Invalidate();
        var after = await settings.GetAsync();

        Assert.NotSame(before, after);
        Assert.Equal(before.Currency.Symbol, after.Currency.Symbol);
    }

    [Fact]
    public async Task Direct_database_changes_stay_hidden_until_invalidated_and_saves_invalidate_automatically()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = Settings(scope);
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await settings.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Localization.CurrencySymbol] = "T1A" });
        Assert.Equal("T1A", (await settings.GetAsync()).Currency.Symbol);

        // change the row behind the cache's back: the cached snapshot must still win
        var row = await db.Set<Setting>().FirstAsync(s => s.Key == SettingKeys.Localization.CurrencySymbol);
        row.Value = "T1B";
        await db.SaveChangesAsync();
        Assert.Equal("T1A", (await settings.GetAsync()).Currency.Symbol);

        settings.Invalidate();
        Assert.Equal("T1B", (await settings.GetAsync()).Currency.Symbol);

        // a normal save invalidates by itself, in every scope
        using var other = _factory.Services.CreateScope();
        await Settings(other).SaveAsync(new Dictionary<string, string?> { [SettingKeys.Localization.CurrencySymbol] = "T1C" });
        Assert.Equal("T1C", (await settings.GetAsync()).Currency.Symbol);
        Assert.Equal("T1C", settings.Current.Currency.Symbol);
    }

    [Fact]
    public async Task Unsafe_theme_colors_are_rejected_and_nothing_is_saved()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = Settings(scope);
        var key = SettingKeys.Theme.Light("inkSoft");

        await Assert.ThrowsAsync<ArgumentException>(() =>
            settings.SaveAsync(new Dictionary<string, string?> { [key] = "red;}body{display:none" }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            settings.SaveAsync(new Dictionary<string, string?> { [key] = "url(javascript:alert(1))" }));

        await settings.SaveAsync(new Dictionary<string, string?> { [key] = "#112233" });
        Assert.Equal("#112233", (await settings.GetGroupAsync(SettingKeys.Groups.Theme))[key]);
    }

    [Fact]
    public async Task Unknown_keys_are_ignored_and_the_secret_key_cannot_be_written_through_save()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = Settings(scope);
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await settings.SaveAsync(new Dictionary<string, string?>
        {
            ["t1.totally.unknown"] = "x",
            [SettingKeys.Payment.StorePasswordEncrypted] = "plain-text-attempt"
        });

        Assert.False(await db.Set<Setting>().AnyAsync(s => s.Key == "t1.totally.unknown"));
        var pwRow = await db.Set<Setting>().FirstOrDefaultAsync(s => s.Key == SettingKeys.Payment.StorePasswordEncrypted);
        Assert.NotEqual("plain-text-attempt", pwRow?.Value);
    }

    [Fact]
    public async Task Store_password_is_encrypted_at_rest_round_trips_and_is_never_returned_to_forms()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = Settings(scope);
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        const string secret = "t1-test-store-secret";

        await settings.SetSslCommerzStorePasswordAsync(secret);

        var row = await db.Set<Setting>().AsNoTracking().FirstAsync(s => s.Key == SettingKeys.Payment.StorePasswordEncrypted);
        Assert.False(string.IsNullOrEmpty(row.Value));
        Assert.DoesNotContain(secret, row.Value!);
        Assert.Equal(secret, await settings.GetSslCommerzStorePasswordAsync());

        var group = SettingsDefaults.GroupOf(SettingKeys.Payment.StorePasswordEncrypted)!;
        var form = await settings.GetGroupAsync(group);
        Assert.Equal("", form[SettingKeys.Payment.StorePasswordEncrypted]);
        Assert.DoesNotContain(form.Values, v => v.Contains(secret));

        await settings.SetSslCommerzStorePasswordAsync("");
        Assert.True(string.IsNullOrEmpty(await settings.GetSslCommerzStorePasswordAsync()));
    }

    [Fact]
    public async Task EnsureDefaults_restores_missing_rows_but_never_overwrites_existing_values()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = Settings(scope);
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await settings.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Localization.CurrencySymbol] = "T1KEEP" });
        var missing = await db.Set<Setting>().FirstAsync(s => s.Key == SettingKeys.Localization.CurrencyCode);
        db.Set<Setting>().Remove(missing);
        await db.SaveChangesAsync();

        await settings.EnsureDefaultsAsync();

        Assert.True(await db.Set<Setting>().AnyAsync(s => s.Key == SettingKeys.Localization.CurrencyCode));
        Assert.Equal("T1KEEP", (await settings.GetAsync()).Currency.Symbol);
    }
}

/// <summary>T1: localization fallback (bn, then en, then the key itself) and the request localizer.</summary>
public class T1LocalizationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "t1-i18n-" + Guid.NewGuid().ToString("N"));
    private readonly CultureInfo _originalUi = CultureInfo.CurrentUICulture;
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    public T1LocalizationTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "en"));
        Directory.CreateDirectory(Path.Combine(_root, "bn"));
        File.WriteAllText(Path.Combine(_root, "en", "a.json"), JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["t1.both"] = "English both",
            ["t1.onlyEn"] = "English only",
            ["t1.emptyBn"] = "English for empty",
            ["t1.fmt"] = "Hello {0}, you have {1} items",
            ["t1.badFmt"] = "Broken {0} {1} {",
        }));
        File.WriteAllText(Path.Combine(_root, "bn", "a.json"), JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["t1.both"] = "বাংলা উভয়",
            ["t1.emptyBn"] = "",
            ["t1.fmt"] = "হ্যালো {0}, আপনার {1} টি আইটেম",
        }));
        // a second module file: keys from all files merge
        File.WriteAllText(Path.Combine(_root, "en", "b.json"), JsonSerializer.Serialize(new Dictionary<string, string> { ["t1.second"] = "Second" }));
    }

    public void Dispose()
    {
        CultureInfo.CurrentUICulture = _originalUi;
        CultureInfo.CurrentCulture = _originalCulture;
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private LocalizationStore Store() => new(_root, NullLogger<LocalizationStore>.Instance);

    private static void Use(string culture)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        CultureInfo.CurrentCulture = new CultureInfo(culture);
    }

    [Fact]
    public void Resolve_prefers_the_current_language()
    {
        Assert.Equal("বাংলা উভয়", Store().Resolve("bn", "t1.both"));
        Assert.Equal("English both", Store().Resolve("en", "t1.both"));
    }

    [Fact]
    public void Resolve_falls_back_from_bangla_to_english()
    {
        Assert.Equal("English only", Store().Resolve("bn", "t1.onlyEn"));
        Assert.Equal("English for empty", Store().Resolve("bn", "t1.emptyBn")); // empty counts as missing
        Assert.Equal("Second", Store().Resolve("bn", "t1.second"));
    }

    [Fact]
    public void Resolve_falls_back_to_the_key_when_nothing_exists()
    {
        Assert.Equal("t1.nope", Store().Resolve("bn", "t1.nope"));
        Assert.Equal("t1.nope", Store().Resolve("en", "t1.nope"));
        Assert.Equal("English both", Store().Resolve("de", "t1.both")); // unknown culture: English
    }

    [Fact]
    public void Reload_picks_up_changed_files()
    {
        var store = Store();
        Assert.Equal("t1.late", store.Resolve("en", "t1.late"));
        File.WriteAllText(Path.Combine(_root, "en", "c.json"), "{ \"t1.late\": \"Late\" }");
        store.Reload();
        Assert.Equal("Late", store.Resolve("en", "t1.late"));
    }

    [Fact]
    public void A_corrupt_file_does_not_take_the_other_files_down()
    {
        File.WriteAllText(Path.Combine(_root, "en", "broken.json"), "{ this is not json");
        var store = Store();
        Assert.Equal("English both", store.Resolve("en", "t1.both"));
    }

    [Fact]
    public void RequestLocalizer_follows_the_current_ui_culture()
    {
        var loc = new RequestLocalizer(Store());

        Use("bn");
        Assert.Equal("bn", loc.Language);
        Assert.True(loc.IsBangla);
        Assert.Equal("বাংলা উভয়", loc["t1.both"]);
        Assert.Equal("English only", loc["t1.onlyEn"]);

        Use("bn-BD");
        Assert.Equal("bn", loc.Language);

        Use("en");
        Assert.Equal("en", loc.Language);
        Assert.False(loc.IsBangla);
        Assert.Equal("English both", loc["t1.both"]);

        Use("fr"); // unsupported cultures behave as English
        Assert.Equal("en", loc.Language);
        Assert.Equal("English both", loc["t1.both"]);
    }

    [Fact]
    public void RequestLocalizer_formats_arguments_and_survives_bad_format_strings()
    {
        var loc = new RequestLocalizer(Store());
        Use("en");
        Assert.Equal("Hello Rina, you have 3 items", loc.Get("t1.fmt", "Rina", 3));
        Use("bn");
        Assert.Equal("হ্যালো Rina, আপনার 3 টি আইটেম", loc.Get("t1.fmt", "Rina", 3));
        Assert.Equal("Broken {0} {1} {", loc.Get("t1.badFmt", "x")); // FormatException is swallowed
        Assert.Equal("t1.unknown", loc.Get("t1.unknown", "x"));
    }

    [Fact]
    public void RequestLocalizer_Exists_checks_current_culture_then_english()
    {
        var loc = new RequestLocalizer(Store());
        Use("bn");
        Assert.True(loc.Exists("t1.onlyEn"));
        Assert.True(loc.Exists("t1.both"));
        Assert.False(loc.Exists("t1.nope"));
    }

    [Fact]
    public void Shipped_resource_files_have_a_bangla_text_for_every_english_key()
    {
        var store = new LocalizationStore(TestPaths.WebProject("Resources", "i18n"), NullLogger<LocalizationStore>.Instance);
        var missing = store.Keys("en").Where(k => !store.TryGet("bn", k, out _)).OrderBy(k => k).ToList();
        Assert.True(missing.Count == 0, "Keys without Bangla text: " + string.Join(", ", missing.Take(40)));
    }

    [Fact]
    public void Shipped_resource_files_translate_common_keys()
    {
        var store = new LocalizationStore(TestPaths.WebProject("Resources", "i18n"), NullLogger<LocalizationStore>.Instance);
        Assert.Equal("Save", store.Resolve("en", "shared.save"));
        Assert.Equal("সংরক্ষণ করুন", store.Resolve("bn", "shared.save"));
    }
}

/// <summary>T1: language switch controller sets the culture cookie safely.</summary>
public class T1CultureSwitchTests : IClassFixture<BakkahWebFactory>
{
    private readonly WebApplicationFactory<Program> _factory;

    public T1CultureSwitchTests(BakkahWebFactory factory)
    {
        factory.SeedAsync().GetAwaiter().GetResult();
        _factory = factory;
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string CultureCookie(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith(".AspNetCore.Culture=", StringComparison.Ordinal)) ?? ""
            : "";

    [Fact]
    public async Task Switching_to_bangla_sets_the_culture_cookie_and_redirects_back()
    {
        var response = await Client().GetAsync("/Localization/Set?culture=bn&returnUrl=%2FProperty");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Property", response.Headers.Location!.OriginalString);
        var cookie = CultureCookie(response);
        Assert.Contains("c%3Dbn", cookie);
        Assert.Contains("uic%3Dbn", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Switching_back_to_english_works()
    {
        var response = await Client().GetAsync("/Localization/Set?culture=EN&returnUrl=%2F");
        Assert.Contains("c%3Den", CultureCookie(response));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("")]
    [InlineData("bn%3Bdrop")]
    public async Task Unsupported_cultures_fall_back_to_english(string culture)
    {
        var response = await Client().GetAsync("/Localization/Set?culture=" + culture);
        Assert.Contains("c%3Den", CultureCookie(response));
    }

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("//evil.example/phish")]
    [InlineData("/\\evil.example")]
    public async Task Return_url_must_be_local(string returnUrl)
    {
        var response = await Client().GetAsync("/Localization/Set?culture=bn&returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task The_endpoint_is_public_for_anonymous_visitors()
    {
        var response = await Client().GetAsync("/Localization/Set?culture=bn");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain("login", response.Headers.Location!.OriginalString, StringComparison.OrdinalIgnoreCase);
    }
}
