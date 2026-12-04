using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.UiTests;

/// <summary>
/// LT5: lead system in a real browser (public capture and automatic duplicate merge, Kanban drag, lead timeline, own-scope visibility,
/// AI settings key masking, light/dark and en/bn without console errors). Runs only against the throwaway TestSql database.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class LT5LeadUiTests
{
    private const string OwnRole = "Lt5OwnLeadsRole";
    private const string OwnEmail = "lt5.own@bakkahholdings.test";
    private const string OwnPassword = "Lt5-Own-Pass-123!";
    private const string KeyMarker = "sk-ant-LT5marker0123456789abcdefXYZ";

    private static readonly SemaphoreSlim OwnUserLock = new(1, 1);

    private readonly UiFixture _fixture;

    public LT5LeadUiTests(UiFixture fixture) => _fixture = fixture;

    // ---------- helpers ----------

    /// <summary>The fixture hosts the app privately; reach its service provider without editing the fixture (see report).</summary>
    private IServiceProvider Services()
    {
        var factory = typeof(UiFixture).GetField("_factory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_fixture)!;
        return (IServiceProvider)factory.GetType().GetProperty("Services")!.GetValue(factory)!;
    }

    private static string RandomPhone() => "017" + Random.Shared.Next(10_000_000, 99_999_999);

    private async Task<int> CreateLeadAsync(string name, string phone, string? ownerUserId)
    {
        using var scope = Services().CreateScope();
        var leads = scope.ServiceProvider.GetRequiredService<ILeadService>();
        var result = await leads.CreateOrMergeAsync(new LeadSubmission
        {
            Name = name,
            Phone = phone,
            SourceCode = LeadSourceCodes.Manual,
            FormKey = "lt5-seed"
        });
        var id = result.LeadId ?? throw new InvalidOperationException("Seed lead was not created.");
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Leads.Where(l => l.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(l => l.OwnerUserId, ownerUserId)
            .SetProperty(l => l.CreatedByUserId, (string?)null));
        return id;
    }

    private async Task<string> EnsureOwnUserAsync()
    {
        await OwnUserLock.WaitAsync();
        try
        {
            using var scope = Services().CreateScope();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            var existing = await users.FindByEmailAsync(OwnEmail);
            if (existing != null) return existing.Id;

            if (!await roles.RoleExistsAsync(OwnRole)) await roles.CreateAsync(new IdentityRole(OwnRole));
            var role = (await roles.FindByNameAsync(OwnRole))!;
            foreach (var key in new[] { Permissions.Dashboard.View, Permissions.Leads.ViewOwn })
                await roles.AddClaimAsync(role, new Claim(RoleNames.PermissionClaimType, key));

            var user = new ApplicationUser { UserName = OwnEmail, Email = OwnEmail, FirstName = "Own", LastName = "Leads", EmailConfirmed = true };
            var created = await users.CreateAsync(user, OwnPassword);
            if (!created.Succeeded) throw new InvalidOperationException("Could not create the own-leads test user.");
            await users.AddToRoleAsync(user, OwnRole);
            return user.Id;
        }
        finally
        {
            OwnUserLock.Release();
        }
    }

    private async Task<string> AdminIdAsync()
    {
        using var scope = Services().CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await users.FindByEmailAsync(_fixture.AdminEmail))!.Id;
    }

    private async Task<int> CountOpenLeadsByPhoneAsync(string phone)
    {
        using var scope = Services().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var normalized = LeadNormalizer.NormalizePhone(phone);
        return await db.Leads.CountAsync(l => l.NormalizedPhone == normalized && l.MergedIntoLeadId == null);
    }

    private static async Task<string[]> DetailHrefsAsync(UiSession s) =>
        await s.Page.Locator("a[href*='/Admin/Leads/Details/']")
            .EvaluateAllAsync<string[]>("els => [...new Set(els.map(e => e.getAttribute('href')))]");

    // ---------- public capture + automatic duplicate merge ----------

    private static async Task SubmitContactFormAsync(UiSession s, string name, string email, string phone, string message)
    {
        await s.GotoAsync("/Contact");
        await s.Page.Locator("#cName").FillAsync(name);
        await s.Page.Locator("#cEmail").FillAsync(email);
        await s.Page.Locator("#cPhone").FillAsync(phone);
        await s.Page.Locator("#cMessage").FillAsync(message);
        var consent = s.Page.Locator("#cConsent");
        if (await consent.CountAsync() > 0 && !await consent.IsCheckedAsync()) await consent.CheckAsync();
        await s.Page.Locator("form[action*='/Contact'] button[type=submit]").First.ClickAsync();
        await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    }

    [UiFact]
    public async Task Public_form_creates_a_lead_and_a_second_submission_with_the_same_phone_merges_into_it()
    {
        var phone = RandomPhone();
        var tag = Guid.NewGuid().ToString("N")[..6];

        await using (var visitor = await _fixture.NewSessionAsync())
        {
            await SubmitContactFormAsync(visitor, "Lt5 First " + tag, $"lt5.first.{tag}@lt5mail.net", phone, "First message " + tag);
            visitor.AssertNoProblems("first contact submission");
        }
        Assert.Equal(1, await CountOpenLeadsByPhoneAsync(phone));

        // Same person again: different name and email, the phone written in the +880 international form.
        var international = "+880" + phone[1..];
        await using (var visitor = await _fixture.NewSessionAsync())
        {
            await SubmitContactFormAsync(visitor, "Lt5 Second " + tag, $"lt5.second.{tag}@lt5mail.net", international, "Second message " + tag);
        }
        Assert.Equal(1, await CountOpenLeadsByPhoneAsync(phone));

        // The admin sees exactly one lead for that phone, and its timeline holds the merged submission.
        await using var admin = await _fixture.NewSessionAsync();
        await admin.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);
        await admin.GotoAsync("/Admin/Leads?Q=" + Uri.EscapeDataString(phone));
        var hrefs = await DetailHrefsAsync(admin);
        Assert.Single(hrefs);

        await admin.GotoAsync(hrefs[0]);
        var body = await admin.Page.Locator("main").InnerTextAsync();
        Assert.Contains("Second message " + tag, body);
        Assert.True(await admin.Page.Locator(".lead-timeline li").CountAsync() >= 2,
            "Timeline should hold the creation and the merged duplicate submission.");
        await admin.ScreenshotAsync("lt5-lead-duplicate-merged");
        admin.AssertNoProblems("lead detail after duplicate merge");
    }

    // ---------- Kanban ----------

    [UiFact]
    public async Task Kanban_drag_moves_a_lead_to_another_stage_and_the_move_persists()
    {
        var name = "Lt5 Board " + Guid.NewGuid().ToString("N")[..6];
        var leadId = await CreateLeadAsync(name, RandomPhone(), await AdminIdAsync());

        await using var s = await _fixture.NewSessionAsync(1600, 1000);
        await s.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);
        await s.GotoAsync("/Admin/LeadBoard");

        var card = s.Page.Locator($".lead-card[data-lead-id='{leadId}']");
        await card.WaitForAsync();
        var fromStage = await card.GetAttributeAsync("data-stage-id");

        // First open-type column that is not the card's current one.
        var openStageIds = await s.Page.Locator(".lead-col[data-stage-type='0']")
            .EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('data-stage-id'))");
        var toStage = openStageIds.First(id => id != fromStage);

        await card.DragToAsync(s.Page.Locator($".lead-col[data-stage-id='{toStage}'] .lead-cards"));

        var moved = s.Page.Locator($".lead-col[data-stage-id='{toStage}'] .lead-card[data-lead-id='{leadId}']");
        await moved.WaitForAsync();

        // Persisted: a fresh load still shows it in the target column.
        await s.GotoAsync("/Admin/LeadBoard");
        Assert.Equal(1, await s.Page.Locator($".lead-col[data-stage-id='{toStage}'] .lead-card[data-lead-id='{leadId}']").CountAsync());
        await s.ScreenshotAsync("lt5-kanban-after-drag");

        // The stage change is on the lead timeline.
        await s.GotoAsync("/Admin/Leads/Details/" + leadId);
        Assert.True(await s.Page.Locator(".lead-event--stagechanged").CountAsync() >= 1, "Timeline has no stage change entry after the drag.");
        s.AssertNoProblems("kanban board and lead timeline");
    }

    // ---------- Lead detail ----------

    [UiFact]
    public async Task Lead_detail_shows_the_timeline_and_a_logged_note_appears_in_it()
    {
        var name = "Lt5 Detail " + Guid.NewGuid().ToString("N")[..6];
        var leadId = await CreateLeadAsync(name, RandomPhone(), await AdminIdAsync());
        var note = "Note " + Guid.NewGuid().ToString("N")[..8];

        await using var s = await _fixture.NewSessionAsync();
        await s.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);
        var response = await s.GotoAsync("/Admin/Leads/Details/" + leadId);
        Assert.Equal(200, response?.Status);
        Assert.Contains(name, await s.Page.Locator("h1.lead-title").InnerTextAsync());
        Assert.True(await s.Page.Locator("#timeline").IsVisibleAsync());

        await s.Page.Locator("[data-tab='notes']").ClickAsync();
        await s.Page.Locator("#noteBody").FillAsync(note);
        await s.Page.Locator("#notes form button[type=submit]").First.ClickAsync();
        await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        await s.GotoAsync("/Admin/Leads/Details/" + leadId);
        Assert.Contains(note, await s.Page.Locator("#timeline").InnerTextAsync());
        await s.ScreenshotAsync("lt5-lead-detail-timeline");
        s.AssertNoProblems("lead detail");
    }

    // ---------- Visibility ----------

    [UiFact]
    public async Task Own_scope_user_sees_only_own_leads_and_cannot_open_anothers_by_url()
    {
        var ownerId = await EnsureOwnUserAsync();
        var tag = Guid.NewGuid().ToString("N")[..6];
        var mine = await CreateLeadAsync("Lt5 Mine " + tag, RandomPhone(), ownerId);
        var theirs = await CreateLeadAsync("Lt5 Theirs " + tag, RandomPhone(), await AdminIdAsync());

        await using var s = await _fixture.NewSessionAsync();
        await s.LoginAsync(OwnEmail, OwnPassword);

        await s.GotoAsync("/Admin/Leads");
        var list = await s.Page.Locator("main").InnerTextAsync();
        Assert.Contains("Lt5 Mine " + tag, list);
        Assert.DoesNotContain("Lt5 Theirs " + tag, list);

        await s.GotoAsync("/Admin/LeadBoard");
        Assert.Equal(1, await s.Page.Locator($".lead-card[data-lead-id='{mine}']").CountAsync());
        Assert.Equal(0, await s.Page.Locator($".lead-card[data-lead-id='{theirs}']").CountAsync());

        var own = await s.GotoAsync("/Admin/Leads/Details/" + mine);
        Assert.Equal(200, own?.Status);

        var other = await s.GotoAsync("/Admin/Leads/Details/" + theirs);
        Assert.NotEqual(200, other?.Status); // 404 or the branded 403, never the lead
        Assert.DoesNotContain("Lt5 Theirs " + tag, await s.Page.ContentAsync());

        // No create / settings / AI settings permission.
        foreach (var path in new[] { "/Admin/LeadQuickAdd", "/Admin/LeadStages", "/Admin/AiSettings" })
        {
            var denied = await s.GotoAsync(path);
            Assert.Equal(403, denied?.Status);
        }
    }

    // ---------- AI settings ----------

    [UiFact]
    public async Task Ai_settings_page_never_shows_the_saved_api_key()
    {
        await using var s = await _fixture.NewSessionAsync();
        await s.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);
        await s.GotoAsync("/Admin/AiSettings");

        var firstKey = s.Page.Locator("input[name='Providers[0].NewApiKey']");
        Assert.Equal("password", await firstKey.GetAttributeAsync("type"));
        await firstKey.FillAsync(KeyMarker);
        await s.Page.Locator("form[data-ai-settings] button[type=submit]").First.ClickAsync();
        await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        await s.GotoAsync("/Admin/AiSettings");
        Assert.DoesNotContain(KeyMarker, await s.Page.ContentAsync());
        Assert.Equal("", await s.Page.Locator("input[name='Providers[0].NewApiKey']").InputValueAsync());
        Assert.True(await s.Page.Locator("[data-ai-provider] .badge-success").CountAsync() >= 1, "The 'key saved' badge is missing.");
        await s.ScreenshotAsync("lt5-ai-settings-key-saved");
        s.AssertNoProblems("AI settings");
    }

    // ---------- theme + language ----------

    [UiTheory]
    [InlineData("light", "en")]
    [InlineData("dark", "en")]
    [InlineData("light", "bn")]
    [InlineData("dark", "bn")]
    public async Task Lead_screens_render_without_console_errors_in_every_theme_and_language(string theme, string culture)
    {
        var leadId = await CreateLeadAsync("Lt5 Render " + Guid.NewGuid().ToString("N")[..6], RandomPhone(), await AdminIdAsync());

        await using var s = await _fixture.NewSessionAsync(1400, 900, theme == "dark" ? ColorScheme.Dark : ColorScheme.Light);
        await s.LoginAsync(_fixture.AdminEmail, _fixture.AdminPassword);
        await s.SetLanguageAsync(culture, "/Admin/Leads");

        foreach (var path in new[] { "/Admin/Leads", "/Admin/LeadBoard", "/Admin/Leads/Details/" + leadId, "/Admin/AiSettings" })
        {
            var response = await s.GotoAsync(path);
            Assert.Equal(200, response?.Status);
            Assert.Equal(culture, await s.Page.EvaluateAsync<string>("() => document.documentElement.lang"));
            await s.EnsureThemeAsync(theme);
            Assert.True(await s.HorizontalOverflowAsync() <= 1, $"Horizontal overflow on {path} ({theme}/{culture}).");
            await s.ScreenshotAsync($"lt5-{theme}-{culture}-{path.Trim('/').Replace('/', '-')}");
        }
        s.AssertNoProblems($"lead screens {theme}/{culture}");
    }
}
