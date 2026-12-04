using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Navigation;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Leads;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>Lead foundation: normalization, visibility filter, catalog entries, seed, settings, AI secret handling.</summary>
public class LeadFoundationTests
{
    [Theory]
    [InlineData("+8801712345678", "8801712345678")]
    [InlineData("8801712345678", "8801712345678")]
    [InlineData("008801712345678", "8801712345678")]
    [InlineData("01712345678", "8801712345678")]
    [InlineData("1712345678", "8801712345678")]
    [InlineData("01712-345 678", "8801712345678")]
    [InlineData("+880 1712 345678", "8801712345678")]
    [InlineData("+88001712345678", "8801712345678")]
    [InlineData("০১৭১২৩৪৫৬৭৮", "8801712345678")]
    public void Phone_numbers_normalize_to_one_bangladesh_key(string input, string expected) =>
        Assert.Equal(expected, LeadNormalizer.NormalizePhone(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12")]
    public void Unusable_phone_values_have_no_key(string? input) => Assert.Null(LeadNormalizer.NormalizePhone(input));

    [Fact]
    public void Emails_are_trimmed_lowercased_and_validated()
    {
        Assert.Equal("a.b@example.com", LeadNormalizer.NormalizeEmail("  A.B@Example.COM "));
        Assert.Null(LeadNormalizer.NormalizeEmail("not-an-email"));
        Assert.Null(LeadNormalizer.NormalizeEmail("a@b"));
        Assert.Null(LeadNormalizer.NormalizeEmail("a b@c.com"));
    }

    [Fact]
    public void Csv_cells_that_start_a_formula_are_neutralized() =>
        Assert.All(new[] { "=1+1", "+1", "-1", "@SUM(A1)" }, v => Assert.StartsWith("'", LeadNormalizer.CsvSafe(v)));

    [Fact]
    public void Scope_filter_limits_own_and_team_and_hides_everything_for_none()
    {
        var leads = new[]
        {
            new Lead { Id = 1, OwnerUserId = "me" },
            new Lead { Id = 2, OwnerUserId = "mate" },
            new Lead { Id = 3, OwnerUserId = "other" },
            new Lead { Id = 4, CreatedByUserId = "me", OwnerUserId = "other" },
            new Lead { Id = 5, OwnerUserId = null, TeamId = 7 }
        }.AsQueryable();

        Assert.Equal(new[] { 1, 4 }, LeadScopeFilter.Apply(leads, LeadScope.Own("me")).Select(l => l.Id).OrderBy(i => i));
        var team = new LeadScope(LeadScopeLevel.Team, "me", new[] { "me", "mate" }, new[] { 7 });
        Assert.Equal(new[] { 1, 2, 4, 5 }, LeadScopeFilter.Apply(leads, team).Select(l => l.Id).OrderBy(i => i));
        Assert.Equal(5, LeadScopeFilter.Apply(leads, LeadScope.All("me")).Count());
        Assert.Empty(LeadScopeFilter.Apply(leads, LeadScope.None("me")));

        Assert.True(LeadScopeFilter.CanAccess(leads.First(l => l.Id == 2), team));
        Assert.False(LeadScopeFilter.CanAccess(leads.First(l => l.Id == 3), team));
        Assert.False(LeadScopeFilter.CanAccess(leads.First(l => l.Id == 3), LeadScope.Own("me")));
    }

    [Fact]
    public void Lead_permissions_menu_entries_and_default_grants_exist()
    {
        foreach (var k in new[] { "leads.view.own", "leads.view.team", "leads.view.all", "leads.create", "leads.edit", "leads.assign",
                     "leads.delete", "leads.export", "leads.import", "leads.settings", "leads.reports", "ai.use", "ai.settings" })
            Assert.True(Permissions.IsKnown(k), k);

        var keys = AdminMenuCatalog.Items.Select(i => i.Key).ToHashSet();
        foreach (var k in new[] { "leads", "lead-board", "lead-tasks", "lead-reports", "lead-import", "lead-settings", "settings-ai" })
            Assert.Contains(k, keys);

        var agent = Permissions.DefaultRoleGrants[RoleNames.Agent];
        Assert.Contains(Permissions.Leads.ViewOwn, agent);
        Assert.DoesNotContain(Permissions.Leads.ViewAll, agent);
        Assert.DoesNotContain(Permissions.Ai.Settings, agent);
        Assert.Contains(Permissions.Leads.ViewAll, Permissions.DefaultRoleGrants[RoleNames.SuperAdmin]);
    }

    [Fact]
    public async Task Seed_creates_the_default_pipeline_once_and_settings_default_to_off()
    {
        using var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var stages = await db.LeadStages.OrderBy(s => s.SortOrder).ToListAsync();
        Assert.Equal(new[] { "new", "contacted", "qualified", "site-visit", "negotiation", "won", "lost" }, stages.Select(s => s.Code));
        Assert.Single(stages.Where(s => s.IsDefault));
        Assert.Equal(LeadStageType.Won, stages.Single(s => s.Code == "won").Type);
        Assert.Equal(LeadStageType.Lost, stages.Single(s => s.Code == "lost").Type);
        Assert.All(stages, s => Assert.False(string.IsNullOrWhiteSpace(s.NameBn)));
        Assert.True(await db.LeadSources.AnyAsync(s => s.Code == LeadSourceCodes.Phone));
        Assert.True(await db.LeadLostReasons.AnyAsync());

        await LeadStarterSeed.SeedAsync(db); // idempotent
        Assert.Equal(7, await db.LeadStages.CountAsync());

        var s = await scope.ServiceProvider.GetRequiredService<ILeadSettingsService>().GetAsync();
        Assert.Equal(0, s.SlaMinutes);
        Assert.Equal(0, s.StaleDays);
        Assert.Equal(90, s.ReopenWindowDays);
        Assert.False(s.RoundRobinEnabled);
    }

    [Fact]
    public async Task Lead_activity_is_append_only_and_logging_a_call_stops_the_sla_clock()
    {
        using var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var activities = scope.ServiceProvider.GetRequiredService<ILeadActivityService>();

        var lead = new Lead
        {
            ReferenceNo = "LD-T-1", Name = "Test", NormalizedPhone = "8801700000001", OwnerUserId = null,
            SourceId = (await db.LeadSources.FirstAsync()).Id, StageId = (await db.LeadStages.FirstAsync()).Id
        };
        db.Leads.Add(lead);
        await db.SaveChangesAsync();

        await activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Created, IsSystem = true });
        Assert.Null((await db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id)).FirstResponseAt);

        // outside the scope: refused, nothing written
        var denied = await activities.LogAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Call, ActorUserId = "u1" }, LeadScope.Own("u1"));
        Assert.False(denied.Success);
        var allowed = await activities.LogAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Call, ActorUserId = "u1" }, LeadScope.All("u1"));
        Assert.True(allowed.Success);
        Assert.NotNull((await db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id)).FirstResponseAt);

        // system-only types cannot be logged by hand
        Assert.False((await activities.LogAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.StageChanged }, LeadScope.All("u1"))).Success);

        var row = await db.LeadActivities.FirstAsync();
        row.Title = "tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Ai_api_key_is_encrypted_never_returned_and_base_urls_are_validated()
    {
        using var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        using var scope = factory.Services.CreateScope();
        var ai = scope.ServiceProvider.GetRequiredService<IAiSettingsService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var model = await ai.GetAsync();
        Assert.False(model.Enabled);
        Assert.False(await ai.IsFeatureAvailableAsync(AiFeature.Summary));

        model.Enabled = true;
        model.ActiveProvider = AiProviderKind.OpenAi;
        model.Providers[AiProviderKind.OpenAi] = new AiProviderConfig { Model = "test-model" };
        model.Features[AiFeature.Summary] = true;
        await ai.SaveAsync(new AiSettingsSave
        {
            Settings = model,
            NewApiKeys = new Dictionary<AiProviderKind, string?> { [AiProviderKind.OpenAi] = "sk-test-secret-value" }
        }, "admin");

        var reread = await ai.GetAsync();
        Assert.True(reread.Providers[AiProviderKind.OpenAi].HasApiKey);
        Assert.False(reread.Providers[AiProviderKind.Anthropic].HasApiKey);
        Assert.True(await ai.IsFeatureAvailableAsync(AiFeature.Summary));
        Assert.False(await ai.IsFeatureAvailableAsync(AiFeature.Translate));

        var stored = await db.Settings.Where(s => s.Key.Contains("apikey")).Select(s => s.Value).ToListAsync();
        Assert.DoesNotContain(stored, v => v != null && v.Contains("sk-test-secret-value"));

        var conn = await ai.GetActiveConnectionAsync();
        Assert.NotNull(conn);
        Assert.Equal("sk-test-secret-value", conn!.ApiKey);
        Assert.DoesNotContain("sk-test", conn.ToString());

        await Assert.ThrowsAsync<ArgumentException>(() => ai.SaveAsync(new AiSettingsSave
        {
            Settings = new AiSettingsModel { Providers = { [AiProviderKind.CustomOpenAiCompatible] = new AiProviderConfig { BaseUrl = "http://169.254.169.254/" } } }
        }, "admin"));
        Assert.True(AiSettingsService.IsSafeBaseUrl("https://api.example.com/v1"));
        Assert.False(AiSettingsService.IsSafeBaseUrl("https://10.0.0.5/v1"));
        Assert.False(AiSettingsService.IsSafeBaseUrl("http://example.com"));

        await ai.RecordUsageAsync(AiProviderKind.OpenAi, 100, 50);
        var usage = await ai.GetUsageAsync();
        Assert.Equal(1, usage.Runs);
        Assert.Equal(150, usage.InputTokens + usage.OutputTokens);
    }
}
