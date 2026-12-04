using System.Net;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Navigation;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>
/// LT2: the lead screens through the real pipeline (routing, authorization, controllers, views) with header-authenticated runtime
/// users. A foreign lead behaves like a missing lead (403/404, never its data), screens without permission are refused, and the sidebar
/// of a role created at runtime shows only what the role may open.
/// </summary>
public class LT2HttpAccessTests : IClassFixture<BakkahWebFactory>
{
    private readonly WebApplicationFactory<Program> _app;

    public LT2HttpAccessTests(BakkahWebFactory factory)
    {
        _app = T4.Open(factory, headerAuth: true);
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    private static bool IsRefusal(HttpResponseMessage r) =>
        r.StatusCode == HttpStatusCode.Forbidden
        || (r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
            && (r.Headers.Location?.OriginalString.Contains("access-denied", StringComparison.OrdinalIgnoreCase) ?? false));

    private static bool IsLoginRedirect(HttpResponseMessage r) =>
        r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
        && (r.Headers.Location?.OriginalString.Contains("Login", StringComparison.OrdinalIgnoreCase) ?? false);

    private static bool IsRefusalOrMissing(HttpResponseMessage r) => IsRefusal(r) || r.StatusCode == HttpStatusCode.NotFound;

    private HttpClient As(string? userId) => T4.Client(_app, userId);

    private static readonly string[] Staff = { Permissions.Leads.ViewOwn, Permissions.Leads.Edit };

    private async Task<LT2World> WorldAsync() => await LT2World.OverAsync(_app.Services);

    // ------------------------------------------------------------------------------------------ list and detail

    [Fact]
    public async Task Anonymous_visitors_are_sent_to_login_for_every_lead_screen()
    {
        using var w = await WorldAsync();
        var anonymous = As(null);
        foreach (var url in new[] { "/Admin/Leads", "/Admin/LeadBoard", "/Admin/LeadTasks", "/Admin/LeadReports", "/Admin/LeadImport/Export", "/Admin/AiSettings", "/Admin/LeadSettings" })
        {
            var r = await anonymous.GetAsync(url);
            Assert.True(IsLoginRedirect(r) || r.StatusCode == HttpStatusCode.Unauthorized, $"{url} answered {(int)r.StatusCode}");
        }
        var post = await anonymous.PostAsync("/Admin/AiAssist/Summary", new StringContent("{\"leadId\":1}", Encoding.UTF8, "application/json"));
        Assert.True(IsLoginRedirect(post) || post.StatusCode == HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_lead_list_shows_own_leads_and_hides_foreign_ones()
    {
        using var w = await WorldAsync();
        var mine = await w.UserAsync("httpown", Staff);
        var other = await w.UserAsync("httpother", Staff);
        await w.AddLeadAsync("H1", mine);
        await w.AddLeadAsync("H2", other);

        var response = await As(mine).GetAsync("/Admin/Leads");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Person H1", html);
        Assert.DoesNotContain("Person H2", html);
        Assert.DoesNotContain("person.h2@example.test", html, StringComparison.OrdinalIgnoreCase);

        // aiming the list filters at the other user's data returns nothing of it
        var aimed = await As(mine).GetAsync("/Admin/Leads?OwnerUserId=" + Uri.EscapeDataString(other) + "&Q=Person%20H2");
        // the search box legitimately echoes what the user typed; only the result rows may not contain the other user's lead
        var aimedHtml = System.Text.RegularExpressions.Regex.Replace(await aimed.Content.ReadAsStringAsync(), "value=\"[^\"]*\"", "value=\"\"");
        Assert.DoesNotContain("Person H2", aimedHtml);
        Assert.DoesNotContain("person.h2@example.test", aimedHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_manager_with_view_all_sees_every_lead()
    {
        using var w = await WorldAsync();
        var agent = await w.UserAsync("httpagent", Staff);
        var boss = await w.UserAsync("httpboss", Staff.Append(Permissions.Leads.ViewAll).ToArray());
        await w.AddLeadAsync("H3", agent);

        var html = await (await As(boss).GetAsync("/Admin/Leads")).Content.ReadAsStringAsync();
        Assert.Contains("Person H3", html);
    }

    [Fact]
    public async Task Detail_and_edit_of_a_foreign_lead_are_refused_like_a_missing_lead()
    {
        using var w = await WorldAsync();
        var mine = await w.UserAsync("httpowner", Staff);
        var intruder = await w.UserAsync("httpintruder", Staff);
        var lead = await w.AddLeadAsync("H4", mine);

        var own = await As(mine).GetAsync($"/Admin/Leads/Details/{lead.Id}");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Contains("Person H4", await own.Content.ReadAsStringAsync());

        foreach (var url in new[] { $"/Admin/Leads/Details/{lead.Id}", $"/Admin/Leads/Edit/{lead.Id}", $"/Admin/Leads/Document/{lead.Id}" })
        {
            var denied = await As(intruder).GetAsync(url);
            var missing = await As(intruder).GetAsync(url.Replace("/" + lead.Id, "/987654"));
            Assert.True(IsRefusalOrMissing(denied), $"{url} answered {(int)denied.StatusCode}");
            Assert.Equal(missing.StatusCode, denied.StatusCode); // no existence oracle
            var body = await denied.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Person H4", body);
            Assert.DoesNotContain("person.h4@example.test", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Detail_needs_a_lead_permission_at_all()
    {
        using var w = await WorldAsync();
        var owner = await w.UserAsync("httpowner2", Staff);
        var nobody = await w.UserAsync("httpnobody", Permissions.Faqs.View);
        var lead = await w.AddLeadAsync("H5", owner);

        Assert.True(IsRefusal(await As(nobody).GetAsync($"/Admin/Leads/Details/{lead.Id}")));
        Assert.True(IsRefusal(await As(nobody).GetAsync("/Admin/Leads")));
        Assert.True(IsRefusal(await As(nobody).GetAsync("/Admin/LeadBoard")));
    }

    [Fact]
    public async Task Edit_screen_needs_the_edit_permission_even_for_the_owner()
    {
        using var w = await WorldAsync();
        var viewer = await w.UserAsync("httpviewer", Permissions.Leads.ViewOwn);
        var lead = await w.AddLeadAsync("H6", viewer);

        Assert.Equal(HttpStatusCode.OK, (await As(viewer).GetAsync($"/Admin/Leads/Details/{lead.Id}")).StatusCode);
        Assert.True(IsRefusal(await As(viewer).GetAsync($"/Admin/Leads/Edit/{lead.Id}")));
    }

    // ------------------------------------------------------------------------------------------ board, tasks, export, reports

    [Fact]
    public async Task Board_and_task_screens_only_show_visible_leads()
    {
        using var w = await WorldAsync();
        var mine = await w.UserAsync("httpboard", Staff);
        var other = await w.UserAsync("httpboardother", Staff);
        var a = await w.AddLeadAsync("H7", mine);
        var b = await w.AddLeadAsync("H8", other);
        await w.AddTaskAsync(a, mine, title: "Task of H7");
        var foreignTask = await w.AddTaskAsync(b, other, title: "Task of H8");

        var board = await As(mine).GetAsync("/Admin/LeadBoard");
        Assert.Equal(HttpStatusCode.OK, board.StatusCode);
        var boardHtml = await board.Content.ReadAsStringAsync();
        Assert.Contains("Person H7", boardHtml);
        Assert.DoesNotContain("Person H8", boardHtml);

        var myDay = await (await As(mine).GetAsync("/Admin/LeadTasks")).Content.ReadAsStringAsync();
        Assert.Contains("Task of H7", myDay);
        Assert.DoesNotContain("Task of H8", myDay);

        var all = await (await As(mine).GetAsync("/Admin/LeadTasks/All?assignee=" + Uri.EscapeDataString(other))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Task of H8", all);
        Assert.DoesNotContain("Person H8", all);

        var edit = await As(mine).GetAsync($"/Admin/LeadTasks/Edit/{foreignTask.Id}");
        Assert.True(IsRefusalOrMissing(edit), $"answered {(int)edit.StatusCode}");
        Assert.DoesNotContain("Task of H8", await edit.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Export_needs_its_permission_and_only_contains_visible_leads()
    {
        using var w = await WorldAsync();
        var plain = await w.UserAsync("httpnoexport", Staff);
        var exporter = await w.UserAsync("httpexporter", Staff.Append(Permissions.Leads.Export).ToArray());
        var other = await w.UserAsync("httpexpother", Staff);
        await w.AddLeadAsync("H9", exporter);
        await w.AddLeadAsync("H10", other);

        Assert.True(IsRefusal(await As(plain).GetAsync("/Admin/LeadImport/Export")));

        var ok = await As(exporter).GetAsync("/Admin/LeadImport/Export");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("text/csv", ok.Content.Headers.ContentType?.MediaType);
        var csv = await ok.Content.ReadAsStringAsync();
        Assert.Contains("LT2-H9", csv);
        Assert.DoesNotContain("LT2-H10", csv);
        Assert.DoesNotContain("person.h10@example.test", csv, StringComparison.OrdinalIgnoreCase);

        // aiming the export filter at somebody else's leads still exports nothing of them
        var aimed = await (await As(exporter).GetAsync("/Admin/LeadImport/Export?OwnerUserId=" + Uri.EscapeDataString(other))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("LT2-H10", aimed);
    }

    [Fact]
    public async Task Reports_need_their_permission_and_a_view_scope()
    {
        using var w = await WorldAsync();
        var noReports = await w.UserAsync("httpnoreports", Staff);
        var analyst = await w.UserAsync("httpanalyst", Staff.Append(Permissions.Leads.Reports).ToArray());

        foreach (var url in new[] { "/Admin/LeadReports", "/Admin/LeadReports/Conversion", "/Admin/LeadReports/ResponseTime", "/Admin/LeadReports/LostReasons", "/Admin/LeadReports/Aging", "/Admin/LeadReports/Forecast" })
        {
            Assert.True(IsRefusal(await As(noReports).GetAsync(url)), url + " must be refused without leads.reports");
            var ok = await As(analyst).GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
    }

    // ------------------------------------------------------------------------------------------ ai endpoints

    [Fact]
    public async Task Ai_endpoints_refuse_users_without_ai_use_and_reject_posts_without_antiforgery()
    {
        using var w = await WorldAsync();
        var noAi = await w.UserAsync("httpnoai", Staff.Append(Permissions.Leads.ViewAll).ToArray());
        var withAi = await w.UserAsync("httpai", Staff.Append(Permissions.Ai.Use).ToArray());
        var lead = await w.AddLeadAsync("H11", withAi);

        foreach (var action in new[] { "Summary", "SuggestReply", "NextAction", "Score" })
        {
            var denied = await As(noAi).PostAsync("/Admin/AiAssist/" + action, new StringContent("{\"leadId\":" + lead.Id + "}", Encoding.UTF8, "application/json"));
            Assert.True(IsRefusal(denied), $"{action} answered {(int)denied.StatusCode} for a user without ai.use");

            var forged = await As(withAi).PostAsync("/Admin/AiAssist/" + action, new StringContent("{\"leadId\":" + lead.Id + "}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode); // antiforgery protected: no token, no run
        }

        // GET is not an AI endpoint at all
        var get = await As(withAi).GetAsync("/Admin/AiAssist/Summary?leadId=" + lead.Id);
        Assert.NotEqual(HttpStatusCode.OK, get.StatusCode);
    }

    [Fact]
    public async Task Ai_settings_screen_is_for_ai_settings_holders_only()
    {
        using var w = await WorldAsync();
        var user = await w.UserAsync("httpaiuse", Staff.Append(Permissions.Ai.Use).ToArray());
        var admin = await w.UserAsync("httpaiadmin", Permissions.Ai.Settings);

        Assert.True(IsRefusal(await As(user).GetAsync("/Admin/AiSettings")));
        Assert.True(IsRefusal(await As(user).GetAsync("/Admin/AiSettings/Runs")));
        Assert.False(IsRefusal(await As(admin).GetAsync("/Admin/AiSettings")));

        // the settings page never echoes a stored key
        const string key = "sk-lt2-http-secret-0001";
        var settings = w.Sp.GetRequiredService<IAiSettingsService>();
        var model = await settings.GetAsync();
        model.Enabled = true;
        model.Providers[BakkahHolding.Domain.Enums.AiProviderKind.OpenAi] = new AiProviderConfig { Model = "m" };
        await settings.SaveAsync(new AiSettingsSave
        {
            Settings = model,
            NewApiKeys = new Dictionary<BakkahHolding.Domain.Enums.AiProviderKind, string?> { [BakkahHolding.Domain.Enums.AiProviderKind.OpenAi] = key }
        }, "admin");
        var html = await (await As(admin).GetAsync("/Admin/AiSettings")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(key, html);
        Assert.DoesNotContain(key, await (await As(admin).GetAsync("/Admin/AiSettings/Runs")).Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------------------------------------ every route

    [Fact]
    public async Task Every_lead_and_ai_get_route_is_permission_protected_and_refused_without_permission()
    {
        using var w = await WorldAsync();
        var nobody = await w.UserAsync("httproutes", Permissions.Faqs.View);
        var routes = T4.AreaRoutes(_app.Services, "Admin")
            .Where(r => r.Url.StartsWith("/Admin/Lead", StringComparison.OrdinalIgnoreCase)
                        || r.Url.StartsWith("/Admin/AiSettings", StringComparison.OrdinalIgnoreCase)
                        || r.Url.StartsWith("/Admin/AiAssist", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(routes.Count >= 25, "route discovery found " + routes.Count);

        var client = As(nobody);
        foreach (var route in routes)
        {
            Assert.True(route.RequiresPermission, route.Url + " has no [HasPermission]");
            Assert.False(route.AllowsAnonymous, route.Url + " is anonymous");
            var r = await client.GetAsync(route.Url);
            Assert.True(IsRefusal(r), $"{route.Url} answered {(int)r.StatusCode} for a user without any lead permission");
        }
    }

    [Fact]
    public async Task Staff_with_view_and_edit_cannot_open_configuration_screens()
    {
        using var w = await WorldAsync();
        var staff = await w.UserAsync("httpstaff", Staff.Append(Permissions.Leads.Create).ToArray());
        var client = As(staff);
        foreach (var url in new[]
                 {
                     "/Admin/LeadSettings", "/Admin/LeadStages", "/Admin/LeadSources", "/Admin/LeadLostReasons", "/Admin/LeadTags", "/Admin/LeadTeams",
                     "/Admin/LeadAssignmentRules", "/Admin/LeadScoringRules", "/Admin/LeadCaptureSettings", "/Admin/LeadSlaSettings",
                     "/Admin/LeadReports", "/Admin/LeadImport", "/Admin/AiSettings"
                 })
        {
            Assert.True(IsRefusal(await client.GetAsync(url)), url + " must need its own permission");
        }
    }

    [Fact]
    public async Task Settings_holders_can_open_configuration_but_it_does_not_unlock_other_leads_data()
    {
        using var w = await WorldAsync();
        var admin = await w.UserAsync("httpcfg", Permissions.Leads.ViewOwn, Permissions.Leads.Settings);
        var owner = await w.UserAsync("httpcfgowner", Staff);
        var lead = await w.AddLeadAsync("H12", owner);

        foreach (var url in new[] { "/Admin/LeadSettings", "/Admin/LeadStages", "/Admin/LeadSources", "/Admin/LeadTags" })
            Assert.False(IsRefusal(await As(admin).GetAsync(url)), url);

        var detail = await As(admin).GetAsync($"/Admin/Leads/Details/{lead.Id}");
        Assert.True(IsRefusalOrMissing(detail));
        Assert.DoesNotContain("Person H12", await detail.Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------------------------------------ menu and role at runtime

    [Fact]
    public async Task A_role_created_at_runtime_sees_only_the_menu_items_it_may_open()
    {
        using var w = await WorldAsync();
        var perms = w.Sp.GetRequiredService<IPermissionService>();

        async Task<HashSet<string>> MenuFor(params string[] keys)
        {
            var user = await w.UserAsync("menu", keys);
            var set = await perms.GetUserPermissionsAsync(user);
            return AdminMenuCatalog.For(AdminMenuCatalog.AreaAdmin, set.Contains).SelectMany(g => g.Items).Select(i => i.Key).ToHashSet();
        }

        var viewer = await MenuFor(Permissions.Leads.ViewOwn);
        Assert.Equal(new[] { "lead-board", "lead-tasks", "leads" }, viewer.Where(k => k.StartsWith("lead")).OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain("settings-ai", viewer);
        Assert.DoesNotContain("lead-reports", viewer);
        Assert.DoesNotContain("lead-import", viewer);
        Assert.DoesNotContain("lead-settings", viewer);

        var analyst = await MenuFor(Permissions.Leads.ViewOwn, Permissions.Leads.Reports);
        Assert.Contains("lead-reports", analyst);
        Assert.DoesNotContain("lead-settings", analyst);
        Assert.DoesNotContain("lead-import", analyst);

        var importer = await MenuFor(Permissions.Leads.ViewOwn, Permissions.Leads.Import);
        Assert.Contains("lead-import", importer);
        Assert.DoesNotContain("lead-reports", importer);

        var configurator = await MenuFor(Permissions.Leads.ViewOwn, Permissions.Leads.Settings);
        Assert.Contains("lead-settings", configurator);
        Assert.DoesNotContain("settings-ai", configurator);

        var aiAdmin = await MenuFor(Permissions.Ai.Settings);
        Assert.Contains("settings-ai", aiAdmin);
        Assert.DoesNotContain("leads", aiAdmin);

        var aiUser = await MenuFor(Permissions.Leads.ViewOwn, Permissions.Ai.Use);
        Assert.DoesNotContain("settings-ai", aiUser);

        Assert.Empty((await MenuFor(Permissions.Faqs.View)).Where(k => k.StartsWith("lead") || k == "settings-ai"));
    }

    [Fact]
    public async Task The_rendered_sidebar_matches_the_role_permissions()
    {
        using var w = await WorldAsync();
        var viewer = await w.UserAsync("httpmenu", Staff);
        var lead = await w.AddLeadAsync("H13", viewer);

        var html = await (await As(viewer).GetAsync($"/Admin/Leads/Details/{lead.Id}")).Content.ReadAsStringAsync();
        foreach (var forbidden in new[] { "/Admin/AiSettings", "/Admin/LeadSettings", "/Admin/Users", "/Admin/Roles" })
            Assert.DoesNotContain("href=\"" + forbidden, html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/Admin/Leads", html);

        var admin = await w.UserAsync("httpmenuadmin", Staff.Append(Permissions.Leads.Settings).Append(Permissions.Ai.Settings).ToArray());
        var adminHtml = await (await As(admin).GetAsync("/Admin/Leads")).Content.ReadAsStringAsync();
        Assert.Contains("/Admin/LeadSettings", adminHtml);
        Assert.Contains("/Admin/AiSettings", adminHtml);
    }

    [Fact]
    public async Task Changing_a_role_changes_what_the_user_can_open_without_a_restart()
    {
        using var w = await WorldAsync();
        var user = await w.UserAsync("httpshift", Staff.Append(Permissions.Leads.Reports).ToArray());
        Assert.Equal(HttpStatusCode.OK, (await As(user).GetAsync("/Admin/LeadReports")).StatusCode);

        await w.Sp.GetRequiredService<IRolePermissionService>().SetRolePermissionsAsync(w.RoleOf[user], Staff);
        Assert.True(IsRefusal(await As(user).GetAsync("/Admin/LeadReports")));

        await w.Sp.GetRequiredService<IRolePermissionService>().SetRolePermissionsAsync(w.RoleOf[user], new[] { Permissions.Faqs.View });
        Assert.True(IsRefusal(await As(user).GetAsync("/Admin/Leads")));
    }

    [Fact]
    public async Task A_role_that_holds_only_view_all_or_view_team_can_still_open_the_lead_list()
    {
        // The role editor lets an admin tick "View all leads" without "View own leads". The visibility service resolves that to the All
        // scope, so the screens must open for it too (documented requirement: hierarchical view scopes).
        using var w = await WorldAsync();
        var allOnly = await w.UserAsync("httpallonly", Permissions.Leads.ViewAll);
        var teamOnly = await w.UserAsync("httpteamonly", Permissions.Leads.ViewTeam);

        foreach (var user in new[] { allOnly, teamOnly })
        {
            var r = await As(user).GetAsync("/Admin/Leads");
            Assert.False(IsRefusal(r), "a role with a wider view scope must not be locked out of the lead list");
        }
    }
}
