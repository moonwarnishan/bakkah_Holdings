using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Helpers;

namespace BakkahHolding.Tests;

/// <summary>Module M1: the public site and auth pages render in the Bakkah design system.</summary>
public class PublicSiteTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public PublicSiteTests(BakkahWebFactory factory)
    {
        factory.SeedAsync().GetAwaiter().GetResult();
        _factory = factory;
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    [InlineData("/")]
    [InlineData("/Property")]
    [InlineData("/Blog")]
    [InlineData("/Contact")]
    [InlineData("/FAQ")]
    [InlineData("/Agents")]
    [InlineData("/Career")]
    [InlineData("/Testimonial")]
    [InlineData("/Identity/Account/Login")]
    [InlineData("/Identity/Account/Register")]
    [InlineData("/Identity/Account/ForgotPassword")]
    public async Task Public_pages_render_with_the_design_system(string url)
    {
        var response = await Client().GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("css/bakkah.css", html);
        Assert.DoesNotContain("bootstrap.min.css", html);
        Assert.DoesNotContain("css/site.css", html);
        Assert.DoesNotContain("premium", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Contact")]
    [InlineData("/Identity/Account/Login")]
    public async Task Pages_have_no_inline_styles_or_handlers(string url)
    {
        var html = await (await Client().GetAsync(url)).Content.ReadAsStringAsync();
        // Style blocks and attributes are blocked by the CSP; the theme variables come from the ThemeStyle component
        // which carries a nonce. Handlers such as onclick= must never appear.
        Assert.DoesNotMatch(new Regex(@"\son(click|change|submit|load)\s*=", RegexOptions.IgnoreCase), html);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"<[a-z][^>]*\sstyle\s*=", RegexOptions.IgnoreCase), html);
    }

    [Fact]
    public async Task Layout_renders_language_switch_theme_toggle_and_footer_from_settings()
    {
        var html = await (await Client().GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-lang-switch=\"en\"", html);
        Assert.Contains("data-lang-switch=\"bn\"", html);
        Assert.Contains("class=\"site-header\"", html);
        Assert.Contains("class=\"site-footer\"", html);
        Assert.Contains("name=\"csrf-token\"", html);
    }

    [Fact]
    public async Task Unknown_route_returns_branded_404_not_a_server_error()
    {
        var response = await Client().GetAsync("/this-page-does-not-exist-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Contact_honeypot_is_accepted_silently_and_invalid_email_is_rejected_without_server_error()
    {
        var client = Client();
        var page = await (await client.GetAsync("/Contact")).Content.ReadAsStringAsync();
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token));

        var invalid = await client.PostAsync("/Contact", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["Name"] = "Tester", ["Email"] = "not-an-email", ["Message"] = "Hello there"
        }));
        Assert.True((int)invalid.StatusCode < 500);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);

        var bot = await client.PostAsync("/Contact", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["Name"] = "Bot", ["Email"] = "bot@example.com", ["Message"] = "spam", ["Website"] = "http://spam.example"
        }));
        Assert.True((int)bot.StatusCode < 500);
    }

    [Fact]
    public async Task Contact_post_without_antiforgery_token_is_rejected()
    {
        var response = await Client().PostAsync("/Contact", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Name"] = "x", ["Email"] = "x@example.com", ["Message"] = "hello"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_page_hides_the_google_button_when_firebase_is_not_configured()
    {
        var html = await (await Client().GetAsync("/Identity/Account/Login")).Content.ReadAsStringAsync();
        // The test configuration has no Firebase web project, so the section must not render.
        Assert.DoesNotContain("data-google-btn", html);
        Assert.Contains("id=\"login-submit\"", html);
    }

    // ---------------- static checks (no server needed) ----------------

    private static HashSet<string> Keys(string lang)
    {
        var path = TestPaths.WebProject("Resources", "i18n", lang, "public.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
    }

    [Fact]
    public void Public_json_has_identical_english_and_bangla_keys_with_no_empty_values()
    {
        var en = Keys("en");
        var bn = Keys("bn");
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(bn));
        Assert.Empty(bn.Except(en));
        Assert.All(en, k => Assert.StartsWith("public.", k));

        foreach (var lang in new[] { "en", "bn" })
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "public.json")));
            Assert.All(doc.RootElement.EnumerateObject(), p => Assert.False(string.IsNullOrWhiteSpace(p.Value.GetString()), p.Name));
        }
    }

    [Fact]
    public void Every_public_key_used_by_views_controllers_and_scripts_is_defined()
    {
        var defined = Keys("en");
        var used = new HashSet<string>();
        var pattern = new Regex("[\"'](public\\.[A-Za-z0-9_.]+)[\"']");
        foreach (var file in Directory.EnumerateFiles(TestPaths.WebProject(), "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cshtml") || f.EndsWith(".cs") || f.EndsWith(".js")) && !f.EndsWith(".min.js"))
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}lib{Path.DirectorySeparatorChar}")))
        {
            foreach (Match m in pattern.Matches(File.ReadAllText(file))) used.Add(m.Groups[1].Value);
        }
        Assert.Empty(used.Except(defined));
    }

    [Fact]
    public void Public_views_use_no_hardcoded_colours_and_no_old_framework_classes()
    {
        var hex = new Regex("#[0-9a-fA-F]{6}\\b|#[0-9a-fA-F]{3}\\b(?![\\w-])");
        foreach (var rel in new[] { "Views/Shared/_Layout.cshtml", "Views/Home/Index.cshtml", "Views/Property/Details.cshtml", "Views/Contact/Index.cshtml", "Areas/Identity/Pages/_AuthLayout.cshtml" })
        {
            var text = File.ReadAllText(TestPaths.WebProject(rel.Split('/')));
            // anchors such as href="#main" are fine; only colour-shaped values count
            var stripped = Regex.Replace(text, "(href|data-bs-target|aria-controls|for|id)=\"#[^\"]*\"", "");
            Assert.DoesNotMatch(hex, stripped);
            Assert.DoesNotContain("navbar-expand", text);
            Assert.DoesNotContain("data-bs-", text);
        }
    }

    [Fact]
    public void Old_assets_are_gone_once_unreferenced()
    {
        foreach (var rel in new[] { "wwwroot/js/premium.js", "wwwroot/css/premium.css", "wwwroot/css/editorial.css", "wwwroot/css/property-detail.css" })
            Assert.False(File.Exists(TestPaths.WebProject(rel.Split('/'))), rel);
    }

    [Fact]
    public void PropertyDisplay_digits_keeps_only_dialable_characters()
    {
        Assert.Equal("8801712345678", PropertyDisplay.Digits("+880 1712-345678"));
        Assert.Equal("+8801712345678", PropertyDisplay.Digits("+880 1712-345678", true));
        Assert.Equal("", PropertyDisplay.Digits(null));
    }

    [Fact]
    public void PropertyDisplay_status_key_maps_unavailable_states_only()
    {
        Assert.Equal("public.status.sold", PropertyDisplay.StatusKey(new Property { Status = PropertyStatus.Sold }));
        Assert.Equal("public.status.rented", PropertyDisplay.StatusKey(new Property { Status = PropertyStatus.Rented }));
        Assert.Null(PropertyDisplay.StatusKey(new Property { Status = PropertyStatus.Available }));
    }

    [Fact]
    public void Form_errors_translate_keys_and_pass_plain_messages_through()
    {
        var vd = new Microsoft.AspNetCore.Mvc.ViewFeatures.ViewDataDictionary(
            new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(),
            new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary());
        vd.ModelState.AddModelError("Email", "public.contact.err.emailRequired");
        Assert.Equal("[public.contact.err.emailRequired]", vd.FieldError("Email", k => "[" + k + "]"));
        Assert.Null(vd.FieldError("Name", k => k));
    }
}
