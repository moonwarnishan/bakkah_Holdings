using Microsoft.Playwright;

namespace BakkahHolding.UiTests;

/// <summary>Admin area in a real browser: login, permission driven sidebar, branded 403, and CMS edits showing on the public site.</summary>
[Collection(UiCollection.Name)]
public sealed class AdminUiTests
{
    private readonly UiFixture _fixture;

    public AdminUiTests(UiFixture fixture) => _fixture = fixture;

    private static Task<string[]> SidebarHrefsAsync(UiSession s) =>
        s.Page.Locator(".dash-sidebar-link").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('href') || '')");

    private static async Task<bool> EventuallyAsync(Func<Task<bool>> check)
    {
        for (var i = 0; i < 12; i++)
        {
            if (await check()) return true;
            await Task.Delay(500);
        }
        return false;
    }

    [UiFact]
    public async Task Super_admin_logs_in_and_sees_the_full_sidebar()
    {
        await using var s = await _fixture.NewSessionAsync();
        await s.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);

        var response = await s.GotoAsync("/Admin/Dashboard");
        Assert.Equal(200, response?.Status);
        Assert.True(await s.Page.Locator("#dashboardSidebar").IsVisibleAsync(), "The dashboard sidebar is not visible.");

        var hrefs = await SidebarHrefsAsync(s);
        Assert.True(hrefs.Length >= 15, $"Super admin sidebar has only {hrefs.Length} items.");
        Assert.Contains("/Admin/Dashboard", hrefs);
        Assert.Contains("/Admin/Users", hrefs);
        Assert.Contains("/Admin/Roles", hrefs);
        Assert.Contains("/Admin/SiteSettings/Theme", hrefs);
        await s.ScreenshotAsync("admin-dashboard-super-admin");

        s.AssertNoProblems("admin dashboard");
    }

    [UiFact]
    public async Task Limited_role_sees_only_permitted_items_and_gets_the_branded_403_by_direct_url()
    {
        await using var s = await _fixture.NewSessionAsync();
        await s.LoginAsync(UiFixture.LimitedEmail, UiFixture.LimitedPassword);

        var dashboard = await s.GotoAsync("/Admin/Dashboard");
        Assert.Equal(200, dashboard?.Status);

        var hrefs = await SidebarHrefsAsync(s);
        Assert.Contains("/Admin/Dashboard", hrefs);
        Assert.Contains("/Admin/TeamMembers", hrefs);
        Assert.DoesNotContain("/Admin/Users", hrefs);
        Assert.DoesNotContain("/Admin/Roles", hrefs);
        Assert.DoesNotContain("/Admin/SiteSettings/Theme", hrefs);
        Assert.DoesNotContain("/Admin/Payments", hrefs);
        Assert.DoesNotContain("/Admin/TeamGroups", hrefs); // needs team.manage, which the role does not have
        await s.ScreenshotAsync("admin-dashboard-limited-role");

        foreach (var forbidden in new[] { "/Admin/Users", "/Admin/SiteSettings/Theme", "/Admin/Roles" })
        {
            var response = await s.GotoAsync(forbidden);
            Assert.Equal(403, response?.Status);
            Assert.Contains("/access-denied", s.Page.Url, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("403", (await s.Page.Locator("main .eyebrow").First.InnerTextAsync()).Trim());
            Assert.True(await s.Page.Locator(".site-header").CountAsync() > 0, "The 403 page is not rendered inside the branded layout.");
            Assert.False(string.IsNullOrWhiteSpace(await s.Page.Locator("main h1").First.InnerTextAsync()));
        }
        await s.ScreenshotAsync("access-denied-403");
    }

    [UiFact]
    public async Task Admin_theme_color_edit_appears_on_the_public_page()
    {
        const string color = "#0b7a4b";

        await using (var admin = await _fixture.NewSessionAsync())
        {
            await admin.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);
            await admin.GotoAsync("/Admin/SiteSettings/Theme");
            await admin.Page.Locator("#t_light_primary").FillAsync(color);
            await admin.ScreenshotAsync("admin-theme-before-save");
            await admin.Page.Locator("#sc-theme-form button[type=submit]").ClickAsync();
            await admin.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            Assert.Equal(color, (await admin.Page.Locator("#t_light_primary").InputValueAsync()).ToLowerInvariant());
        }

        await using var visitor = await _fixture.NewSessionAsync();
        await visitor.GotoAsync("/");
        await visitor.EnsureThemeAsync("light");

        var applied = await EventuallyAsync(async () =>
        {
            await visitor.Page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.NetworkIdle });
            var value = await visitor.Page.EvaluateAsync<string>(
                "() => getComputedStyle(document.documentElement).getPropertyValue('--primary').trim()");
            return string.Equals(value, color, StringComparison.OrdinalIgnoreCase);
        });
        Assert.True(applied, "The edited primary colour never showed up in the public page's --primary variable.");

        var styleText = await visitor.Page.Locator("#bk-theme-vars").InnerTextAsync();
        Assert.Contains(color, styleText, StringComparison.OrdinalIgnoreCase);
        await visitor.ScreenshotAsync("public-home-after-theme-edit");
    }

    [UiFact]
    public async Task Admin_menu_edit_appears_in_the_public_header()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var labelEn = "UiTest Link " + suffix;
        var labelBn = "ইউআই লিংক " + suffix;

        await using (var admin = await _fixture.NewSessionAsync())
        {
            await admin.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);
            await admin.GotoAsync("/Admin/Menus/Create?location=Header");
            await admin.Page.Locator("input[name=LabelEn]").FillAsync(labelEn);
            await admin.Page.Locator("input[name=LabelBn]").FillAsync(labelBn);
            await admin.Page.Locator("input[name=Url]").FillAsync("/team");
            await admin.Page.Locator("form:has(input[name=LabelEn]) button[type=submit]").ClickAsync();
            await admin.Page.WaitForURLAsync(url => !url.Contains("/Create", StringComparison.OrdinalIgnoreCase));
            await admin.ScreenshotAsync("admin-menu-after-save");
        }

        await using var visitor = await _fixture.NewSessionAsync();
        var linkEn = visitor.Page.Locator(".site-nav .nav-link", new PageLocatorOptions { HasTextString = labelEn });

        var shown = await EventuallyAsync(async () =>
        {
            await visitor.GotoAsync("/");
            return await linkEn.CountAsync() > 0;
        });
        Assert.True(shown, "The new header menu item did not appear on the public site.");
        Assert.Equal("/team", await linkEn.First.GetAttributeAsync("href"));
        await visitor.ScreenshotAsync("public-header-with-new-menu-item");

        await visitor.SetLanguageAsync("bn", "/");
        Assert.True(await visitor.Page.Locator(".site-nav .nav-link", new PageLocatorOptions { HasTextString = labelBn }).CountAsync() > 0,
            "The Bangla label of the new menu item is not shown in Bangla.");
    }
}
