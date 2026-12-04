using Microsoft.Playwright;

namespace BakkahHolding.UiTests;

/// <summary>Public pages in a real browser: theme, language, console, layout overflow and text contrast.</summary>
[Collection(UiCollection.Name)]
public sealed class PublicSiteUiTests
{
    private const double MinContrast = 4.5;
    private readonly UiFixture _fixture;

    public PublicSiteUiTests(UiFixture fixture) => _fixture = fixture;

    public static IEnumerable<object[]> PageMatrix()
    {
        foreach (var path in new[] { "/", "/team", "/services", "/Contact" })
        foreach (var theme in new[] { "light", "dark" })
        foreach (var lang in new[] { "en", "bn" })
        {
            yield return new object[] { path, theme, lang };
        }
    }

    [UiTheory]
    [MemberData(nameof(PageMatrix))]
    public async Task Public_page_renders_cleanly_in_theme_and_language(string path, string theme, string lang)
    {
        await using var s = await _fixture.NewSessionAsync(1280, 900);
        var label = $"{(path == "/" ? "home" : path.Trim('/').ToLowerInvariant())}-{theme}-{lang}";

        await s.SetLanguageAsync(lang, path);
        await s.EnsureThemeAsync(theme);

        // theme and language must survive a reload (cookie / localStorage + server-rendered attributes)
        await s.Page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.NetworkIdle });
        Assert.Equal(lang, await s.Page.EvaluateAsync<string>("() => document.documentElement.lang"));
        Assert.Equal(theme, await s.Page.EvaluateAsync<string?>("() => document.documentElement.getAttribute('data-theme')"));

        // 1280px: no horizontal overflow, readable text
        Assert.True(await s.HorizontalOverflowAsync() <= 1, $"Horizontal overflow at 1280px on {label}");
        var contrast = await s.LowestTextContrastAsync();
        Assert.True(contrast >= MinContrast, $"Text contrast {contrast:0.00} < {MinContrast} on {label}");
        await s.ScreenshotAsync($"public-{label}-1280");

        // 375px (phone)
        await s.Page.SetViewportSizeAsync(375, 800);
        await s.Page.WaitForTimeoutAsync(250);
        Assert.True(await s.HorizontalOverflowAsync() <= 1, $"Horizontal overflow at 375px on {label}");
        await s.ScreenshotAsync($"public-{label}-375");

        s.AssertNoProblems(label);
    }

    [UiFact]
    public async Task Language_switch_changes_visible_text_and_back()
    {
        await using var s = await _fixture.NewSessionAsync();
        await s.GotoAsync("/");

        var navFirst = s.Page.Locator(".site-nav .nav-link").First;
        var htmlLang = () => s.Page.EvaluateAsync<string>("() => document.documentElement.lang");

        Assert.Equal("en", await htmlLang());
        var englishText = (await navFirst.InnerTextAsync()).Trim();
        var englishNav = (await s.Page.Locator(".site-nav").InnerTextAsync()).Trim();

        await s.Page.Locator(".header-actions [data-lang-switch=bn]").First.ClickAsync();
        await s.Page.WaitForFunctionAsync("() => document.documentElement.lang === 'bn'");
        var banglaText = (await s.Page.Locator(".site-nav .nav-link").First.InnerTextAsync()).Trim();
        var banglaNav = (await s.Page.Locator(".site-nav").InnerTextAsync()).Trim();

        Assert.NotEqual(englishText, banglaText);
        Assert.NotEqual(englishNav, banglaNav);
        await s.ScreenshotAsync("language-switch-bn");

        await s.Page.Locator(".header-actions [data-lang-switch=en]").First.ClickAsync();
        await s.Page.WaitForFunctionAsync("() => document.documentElement.lang === 'en'");
        Assert.Equal(englishText, (await s.Page.Locator(".site-nav .nav-link").First.InnerTextAsync()).Trim());

        s.AssertNoProblems("language switch");
    }

    [UiFact]
    public async Task Team_page_card_expands_and_collapses()
    {
        await using var s = await _fixture.NewSessionAsync();
        await s.GotoAsync("/team");

        var toggle = s.Page.Locator(".team-card .bio-toggle").First;
        Assert.True(await toggle.CountAsync() > 0, "No team card with an expandable biography was rendered (is the demo seed running?).");

        var bioId = await toggle.GetAttributeAsync("data-bio-toggle");
        var bio = s.Page.Locator("#" + bioId);
        Assert.Equal("false", await toggle.GetAttributeAsync("aria-expanded"));

        await toggle.ClickAsync();
        Assert.Equal("true", await toggle.GetAttributeAsync("aria-expanded"));
        Assert.Contains("expanded", (await bio.GetAttributeAsync("class")) ?? "");
        await s.ScreenshotAsync("team-card-expanded");

        await toggle.ClickAsync();
        Assert.Equal("false", await toggle.GetAttributeAsync("aria-expanded"));
        Assert.DoesNotContain("expanded", (await bio.GetAttributeAsync("class")) ?? "");

        s.AssertNoProblems("team card expand");
    }
}
