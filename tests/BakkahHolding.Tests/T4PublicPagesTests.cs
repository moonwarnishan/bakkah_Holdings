using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>T4: every public page renders (200) in both cultures and both theme markups, with no former-owner branding.</summary>
public class T4PublicPagesTests : IClassFixture<BakkahWebFactory>
{
    // Built from pieces so this file itself never contains the forbidden strings.
    private static readonly string ForbiddenName1 = "North" + " " + "Avenue";
    private static readonly string ForbiddenName2 = "North" + "Avenue";
    private static readonly Regex ForbiddenAcronym = new("(?<![A-Za-z0-9_-])" + "N" + "A" + "P" + "(?![A-Za-z0-9_-])");

    private readonly WebApplicationFactory<Program> _app;

    public T4PublicPagesTests(BakkahWebFactory factory)
    {
        _app = T4.Open(factory, headerAuth: false);
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData("en")]
    [InlineData("bn")]
    public async Task Every_public_page_returns_200_in_the_selected_culture(string culture)
    {
        var client = T4.Client(_app, culture: culture);
        var failures = new List<string>();
        foreach (var url in T4.PublicPages)
        {
            var response = await client.GetAsync(url);
            if (response.StatusCode != HttpStatusCode.OK) { failures.Add($"{url} -> {(int)response.StatusCode}"); continue; }
            var html = await response.Content.ReadAsStringAsync();
            if (!html.Contains($"lang=\"{culture}\"", StringComparison.OrdinalIgnoreCase)) failures.Add($"{url} missing lang=\"{culture}\"");
        }
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task Theme_cookie_is_reflected_in_the_html_data_theme_attribute(string theme)
    {
        var client = T4.Client(_app, theme: theme);
        var failures = new List<string>();
        foreach (var url in T4.PublicPages)
        {
            var response = await client.GetAsync(url);
            if (response.StatusCode != HttpStatusCode.OK) { failures.Add($"{url} -> {(int)response.StatusCode}"); continue; }
            var html = await response.Content.ReadAsStringAsync();
            if (!html.Contains($"data-theme=\"{theme}\"", StringComparison.Ordinal)) failures.Add($"{url} missing data-theme=\"{theme}\"");
        }
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Fact]
    public async Task Public_pages_have_the_theme_toggle_and_the_language_switch()
    {
        var html = await (await T4.Client(_app).GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-theme-toggle", html);
        Assert.Contains("data-lang-switch=\"en\"", html);
        Assert.Contains("data-lang-switch=\"bn\"", html);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("bn")]
    public async Task No_public_page_mentions_the_former_owner(string culture)
    {
        var client = T4.Client(_app, culture: culture);
        var urls = T4.PublicPages.Concat(new[] { "/sitemap.xml", "/sitemap-pages.xml", "/robots.txt" });
        var hits = new List<string>();
        foreach (var url in urls)
        {
            var response = await client.GetAsync(url);
            if (response.StatusCode != HttpStatusCode.OK) continue; // existence is asserted elsewhere
            var body = await response.Content.ReadAsStringAsync();
            if (body.Contains(ForbiddenName1, StringComparison.OrdinalIgnoreCase)
                || body.Contains(ForbiddenName2, StringComparison.OrdinalIgnoreCase)
                || ForbiddenAcronym.IsMatch(body))
                hits.Add(url);
        }
        Assert.True(hits.Count == 0, "Former-owner branding found on: " + string.Join(", ", hits));
    }

    [Fact]
    public async Task Public_pages_carry_the_bakkah_brand()
    {
        var html = await (await T4.Client(_app).GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("Bakkah", html, StringComparison.OrdinalIgnoreCase);
    }
}
