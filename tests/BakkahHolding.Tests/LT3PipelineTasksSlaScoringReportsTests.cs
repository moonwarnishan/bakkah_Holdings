using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Interfaces.Jobs;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Jobs;
using BakkahHolding.Infrastructure.Services.Leads;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Services.Jobs;
using BakkahHolding.Web.Services.LeadJobs;

namespace BakkahHolding.Tests;

/// <summary>
/// LT3: pipeline stage transitions (required lost reason, reopen, bulk, board), append-only activity, task jobs under the job
/// lock, first-response SLA and stale alerts, the scoring engine through the real pipeline, and report numbers against
/// deterministic seeded data with permission scoping. Real services over EF InMemory; the notifier is a recording fake where
/// the recipient matters.
/// </summary>
public class LT3PipelineTasksSlaScoringReportsTests
{
    // ---------------------------------------------------------------- fakes

    private sealed class RecordingNotifier : ILeadNotificationService
    {
        public List<(LeadNotificationKind Kind, int LeadId, string[]? To)> Calls { get; } = new();

        public Task NotifyAsync(LeadNotificationKind kind, int leadId, IReadOnlyCollection<string>? recipientUserIds = null,
            string? detail = null, CancellationToken ct = default)
        {
            Calls.Add((kind, leadId, recipientUserIds?.ToArray()));
            return Task.CompletedTask;
        }
    }

    private sealed class OwnScopeVisibility : ILeadVisibility
    {
        public Task<LeadScope> GetScopeAsync(string userId, CancellationToken ct = default) => Task.FromResult(LeadScope.Own(userId));
        public IQueryable<Lead> Apply(IQueryable<Lead> query, LeadScope scope) => LeadScopeFilter.Apply(query, scope);
        public bool CanAccess(Lead lead, LeadScope scope) => LeadScopeFilter.CanAccess(lead, scope);
        public Task<bool> CanAccessAsync(int leadId, LeadScope scope, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class AllowAllPermissions : IPermissionService
    {
        public Task<IReadOnlySet<string>> GetUserPermissionsAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { Permissions.Leads.ViewOwn, Permissions.Leads.Edit });
        public Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct = default) => Task.FromResult(true);
        public bool Has(ClaimsPrincipal user, string permission) => true;
        public Task PreloadAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.CompletedTask;
        public void InvalidateAll() { }
    }

    // ---------------------------------------------------------------- harness

    private sealed class Harness : IDisposable
    {
        public required BakkahWebFactory Factory { get; init; }
        public required IServiceScope Scope { get; init; }
        public required ApplicationDbContext Db { get; init; }
        public required RecordingNotifier Notes { get; init; }
        public required ILeadSettingsService Settings { get; init; }
        public required ILeadActivityService Activities { get; init; }
        public required ILeadPipelineService Pipeline { get; init; }
        public required ILeadScoringService Scoring { get; init; }
        public required ILeadReportService Reports { get; init; }
        public required LeadTaskService Tasks { get; init; }
        public required LeadSlaService Sla { get; init; }
        public required Dictionary<string, LeadStage> Stages { get; init; }
        public required List<LeadSource> Sources { get; init; }
        public required LeadLostReason Reason { get; init; }
        private int _n;

        public int StageId(string code) => Stages[code].Id;

        public async Task<Lead> AddLeadAsync(string? owner, Action<Lead>? tweak = null)
        {
            _n++;
            var lead = new Lead
            {
                ReferenceNo = "LD-LT3-" + _n, Name = "Lead " + _n, OwnerUserId = owner, SourceId = Sources[0].Id,
                StageId = StageId(LeadStageCodes.New), CreatedAt = DateTime.UtcNow,
                Phone = "0171300000" + _n, NormalizedPhone = LeadNormalizer.NormalizePhone("0171300000" + _n)
            };
            tweak?.Invoke(lead);
            var wantedCreatedAt = lead.CreatedAt;
            Db.Leads.Add(lead);
            await Db.SaveChangesAsync();
            // The DbContext stamps CreatedAt on insert; restore the value the test asked for.
            if (lead.CreatedAt != wantedCreatedAt)
            {
                lead.CreatedAt = wantedCreatedAt;
                await Db.SaveChangesAsync();
            }
            return lead;
        }

        public Task<Lead> ReloadAsync(int id) => Db.Leads.AsNoTracking().FirstAsync(l => l.Id == id);

        public async Task SetSettingsAsync(Action<LeadSettingsModel> change)
        {
            var s = await Settings.GetAsync();
            change(s);
            await Settings.SaveAsync(s, "admin");
        }

        public void Dispose()
        {
            Scope.Dispose();
            Factory.Dispose();
        }
    }

    private static async Task<Harness> StartAsync()
    {
        var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var settings = sp.GetRequiredService<ILeadSettingsService>();
        var activities = sp.GetRequiredService<ILeadActivityService>();
        var notes = new RecordingNotifier();

        foreach (var id in new[] { "u1", "u2", "boss" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant(), Email = id + "@example.test", IsActive = true });
        await db.SaveChangesAsync();

        // Never send real mail from a test run.
        var model = await settings.GetAsync();
        model.EmailNotificationsEnabled = false;
        await settings.SaveAsync(model, "admin");

        var sources = await db.LeadSources.OrderBy(s => s.SortOrder).Take(2).ToListAsync();
        return new Harness
        {
            Factory = factory,
            Scope = scope,
            Db = db,
            Notes = notes,
            Settings = settings,
            Activities = activities,
            Pipeline = sp.GetRequiredService<ILeadPipelineService>(),
            Scoring = sp.GetRequiredService<ILeadScoringService>(),
            Reports = sp.GetRequiredService<ILeadReportService>(),
            Tasks = new LeadTaskService(db, activities, new OwnScopeVisibility(), new AllowAllPermissions(), notes, settings, NullLogger<LeadTaskService>.Instance),
            Sla = new LeadSlaService(db, settings, activities, notes, NullLogger<LeadSlaService>.Instance),
            Stages = await db.LeadStages.ToDictionaryAsync(s => s.Code),
            Sources = sources,
            Reason = await db.LeadLostReasons.OrderBy(r => r.SortOrder).FirstAsync()
        };
    }

    private static LeadTaskInput TaskInput(int leadId, DateTime due, int? reminder = 0, string? assignee = null) => new()
    {
        LeadId = leadId, Title = "Call back", DueAtUtc = due, ReminderMinutesBefore = reminder, AssignedToUserId = assignee
    };

    // ================================================================ PIPELINE

    [Fact]
    public async Task Default_pipeline_is_seeded_ordered_bilingual_with_one_default_and_type_flags()
    {
        using var h = await StartAsync();
        var ordered = await h.Db.LeadStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();

        Assert.Equal(7, ordered.Count);
        Assert.Equal(
            new[] { LeadStageCodes.New, LeadStageCodes.Contacted, LeadStageCodes.Qualified, LeadStageCodes.SiteVisit, LeadStageCodes.Negotiation, LeadStageCodes.Won, LeadStageCodes.Lost },
            ordered.Select(s => s.Code));
        Assert.All(ordered, s => Assert.False(string.IsNullOrWhiteSpace(s.NameBn)));
        Assert.Single(ordered, s => s.IsDefault);
        Assert.Equal(LeadStageType.Open, ordered.Single(s => s.IsDefault).Type);
        Assert.Equal(5, ordered.Count(s => s.Type == LeadStageType.Open));
        Assert.Single(ordered, s => s.Type == LeadStageType.Won);
        Assert.Single(ordered, s => s.Type == LeadStageType.Lost);
        Assert.All(await h.Db.LeadLostReasons.AsNoTracking().ToListAsync(), r => Assert.False(string.IsNullOrWhiteSpace(r.NameBn)));
        // colour tokens only, never a hex value
        Assert.All(ordered, s => Assert.DoesNotContain("#", s.ColorToken));
    }

    [Fact]
    public async Task Moving_between_open_stages_logs_the_transition_and_resets_the_stage_clock()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1", l => l.StageEnteredAt = DateTime.UtcNow.AddDays(-3));
        var scope = LeadScope.Own("u1");
        var contacted = h.StageId(LeadStageCodes.Contacted);

        var moved = await h.Pipeline.MoveToStageAsync(lead.Id, contacted, null, "  spoke on phone  ", scope, "u1");
        Assert.True(moved.Success);

        var after = await h.ReloadAsync(lead.Id);
        Assert.Equal(contacted, after.StageId);
        Assert.False(after.IsClosed);
        Assert.Null(after.ClosedAt);
        Assert.True(after.StageEnteredAt > DateTime.UtcNow.AddMinutes(-1));

        var change = await h.Db.LeadActivities.AsNoTracking().SingleAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.StageChanged);
        Assert.Equal(h.StageId(LeadStageCodes.New), change.FromStageId);
        Assert.Equal(contacted, change.ToStageId);
        Assert.Equal("spoke on phone", change.Body);
        Assert.Equal("u1", change.ActorUserId);
        Assert.False(change.IsSystem);

        // moving to the stage it is already in is a no-op (no second timeline row)
        Assert.True((await h.Pipeline.MoveToStageAsync(lead.Id, contacted, null, null, scope, "u1")).Success);
        Assert.Equal(1, await h.Db.LeadActivities.CountAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.StageChanged));
    }

    [Fact]
    public async Task Lost_requires_an_existing_active_reason_and_failure_changes_nothing()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var scope = LeadScope.Own("u1");
        var lost = h.StageId(LeadStageCodes.Lost);
        var inactive = new LeadLostReason { NameEn = "Retired reason", NameBn = "অবসর", IsActive = false };
        h.Db.LeadLostReasons.Add(inactive);
        await h.Db.SaveChangesAsync();

        foreach (var reasonId in new int?[] { null, 987654, inactive.Id })
        {
            var denied = await h.Pipeline.MoveToStageAsync(lead.Id, lost, reasonId, null, scope, "u1");
            Assert.False(denied.Success);
            Assert.Equal("leads.err.lostReasonRequired", denied.ErrorKey);
        }

        var untouched = await h.ReloadAsync(lead.Id);
        Assert.Equal(h.StageId(LeadStageCodes.New), untouched.StageId);
        Assert.False(untouched.IsClosed);
        Assert.Null(untouched.LostReasonId);
        Assert.False(await h.Db.LeadActivities.AnyAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.StageChanged));

        var ok = await h.Pipeline.MoveToStageAsync(lead.Id, lost, h.Reason.Id, "too expensive", scope, "u1");
        Assert.True(ok.Success);
        var closed = await h.ReloadAsync(lead.Id);
        Assert.True(closed.IsClosed);
        Assert.NotNull(closed.ClosedAt);
        Assert.Equal(h.Reason.Id, closed.LostReasonId);
        Assert.Equal("too expensive", closed.LostNote);
    }

    [Fact]
    public async Task Won_closes_the_lead_without_a_lost_reason()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");

        var won = await h.Pipeline.MoveToStageAsync(lead.Id, h.StageId(LeadStageCodes.Won), null, null, LeadScope.Own("u1"), "u1");
        Assert.True(won.Success);

        var after = await h.ReloadAsync(lead.Id);
        Assert.True(after.IsClosed);
        Assert.NotNull(after.ClosedAt);
        Assert.Null(after.LostReasonId);
        Assert.Null(after.LostNote);
    }

    [Fact]
    public async Task Pipeline_cannot_touch_leads_outside_the_scope_or_use_unknown_stages()
    {
        using var h = await StartAsync();
        var theirs = await h.AddLeadAsync("u2");
        var mine = await h.AddLeadAsync("u1");

        var denied = await h.Pipeline.MoveToStageAsync(theirs.Id, h.StageId(LeadStageCodes.Contacted), null, null, LeadScope.Own("u1"), "u1");
        Assert.Equal("leads.err.notFound", denied.ErrorKey);
        Assert.Equal(h.StageId(LeadStageCodes.New), (await h.ReloadAsync(theirs.Id)).StageId);

        var none = await h.Pipeline.MoveToStageAsync(mine.Id, h.StageId(LeadStageCodes.Contacted), null, null, LeadScope.None("u1"), "u1");
        Assert.Equal("leads.err.notFound", none.ErrorKey);

        Assert.Equal("leads.err.stageNotFound", (await h.Pipeline.MoveToStageAsync(mine.Id, 424242, null, null, LeadScope.Own("u1"), "u1")).ErrorKey);

        // an inactive stage cannot be used either
        var contacted = await h.Db.LeadStages.FirstAsync(s => s.Code == LeadStageCodes.Contacted);
        contacted.IsActive = false;
        await h.Db.SaveChangesAsync();
        Assert.Equal("leads.err.stageNotFound", (await h.Pipeline.MoveToStageAsync(mine.Id, contacted.Id, null, null, LeadScope.Own("u1"), "u1")).ErrorKey);

        // a manager with All sees it
        Assert.True((await h.Pipeline.MoveToStageAsync(theirs.Id, h.StageId(LeadStageCodes.Qualified), null, null, LeadScope.All("boss"), "boss")).Success);
    }

    [Fact]
    public async Task Merged_away_leads_cannot_be_moved()
    {
        using var h = await StartAsync();
        var primary = await h.AddLeadAsync("u1");
        var secondary = await h.AddLeadAsync("u1", l => { l.MergedIntoLeadId = primary.Id; l.MergedAt = DateTime.UtcNow; });

        var result = await h.Pipeline.MoveToStageAsync(secondary.Id, h.StageId(LeadStageCodes.Contacted), null, null, LeadScope.All("boss"), "boss");
        Assert.False(result.Success);
        Assert.Equal("leads.err.notFound", result.ErrorKey);
    }

    [Fact]
    public async Task Reopen_returns_a_closed_lead_to_an_open_stage_and_clears_the_loss()
    {
        using var h = await StartAsync();
        var scope = LeadScope.Own("u1");
        var lead = await h.AddLeadAsync("u1");

        Assert.Equal("leads.pipeline.err.notClosed", (await h.Pipeline.ReopenAsync(lead.Id, null, scope, "u1")).ErrorKey);

        await h.Pipeline.MoveToStageAsync(lead.Id, h.StageId(LeadStageCodes.Lost), h.Reason.Id, "gone", scope, "u1");
        Assert.Equal("leads.err.stageNotFound", (await h.Pipeline.ReopenAsync(lead.Id, h.StageId(LeadStageCodes.Won), scope, "u1")).ErrorKey);
        Assert.True((await h.ReloadAsync(lead.Id)).IsClosed);

        var reopened = await h.Pipeline.ReopenAsync(lead.Id, null, scope, "u1");
        Assert.True(reopened.Success);
        var after = await h.ReloadAsync(lead.Id);
        Assert.False(after.IsClosed);
        Assert.Null(after.ClosedAt);
        Assert.Null(after.LostReasonId);
        Assert.Null(after.LostNote);
        Assert.Equal(h.StageId(LeadStageCodes.New), after.StageId);
        Assert.Contains(await h.Db.LeadActivities.AsNoTracking().Where(a => a.LeadId == lead.Id).Select(a => a.Type).ToListAsync(),
            t => t == LeadActivityType.Reopened);
    }

    [Fact]
    public async Task Reopen_is_refused_when_another_open_lead_now_owns_the_contact()
    {
        using var h = await StartAsync();
        var phone = LeadNormalizer.NormalizePhone("01713999999");
        var closed = await h.AddLeadAsync("u1", l =>
        {
            l.NormalizedPhone = phone; l.StageId = h.StageId(LeadStageCodes.Lost); l.IsClosed = true; l.ClosedAt = DateTime.UtcNow; l.LostReasonId = h.Reason.Id;
        });
        var open = await h.AddLeadAsync("u1", l => l.NormalizedPhone = phone);

        var result = await h.Pipeline.ReopenAsync(closed.Id, null, LeadScope.Own("u1"), "u1");
        Assert.False(result.Success);
        Assert.Equal("leads.err.duplicateContact", result.ErrorKey);
        Assert.Equal(open.Id, result.ConflictLeadId);
        Assert.True((await h.ReloadAsync(closed.Id)).IsClosed);
    }

    [Fact]
    public async Task Bulk_stage_change_needs_a_lost_reason_and_only_touches_visible_leads()
    {
        using var h = await StartAsync();
        var a = await h.AddLeadAsync("u1");
        var b = await h.AddLeadAsync("u1");
        var other = await h.AddLeadAsync("u2");
        var scope = LeadScope.Own("u1");
        var lost = h.StageId(LeadStageCodes.Lost);

        var noReason = await h.Pipeline.BulkAsync(new LeadBulkRequest(new[] { a.Id, b.Id }, LeadBulkAction.ChangeStage, StageId: lost), scope, "u1");
        Assert.Equal(0, noReason.Succeeded);
        Assert.Equal(2, noReason.Skipped);
        Assert.Contains("leads.err.lostReasonRequired", noReason.ErrorKeys);

        var withReason = await h.Pipeline.BulkAsync(
            new LeadBulkRequest(new[] { a.Id, b.Id, other.Id }, LeadBulkAction.ChangeStage, StageId: lost, LostReasonId: h.Reason.Id), scope, "u1");
        Assert.Equal(2, withReason.Succeeded);
        Assert.Equal(1, withReason.Skipped);
        Assert.Equal(lost, (await h.ReloadAsync(a.Id)).StageId);
        Assert.Equal(h.StageId(LeadStageCodes.New), (await h.ReloadAsync(other.Id)).StageId);

        var missingStage = await h.Pipeline.BulkAsync(new LeadBulkRequest(new[] { a.Id }, LeadBulkAction.ChangeStage), scope, "u1");
        Assert.Equal(1, missingStage.Skipped);
    }

    [Fact]
    public async Task Board_has_one_column_per_active_stage_with_true_totals_inside_the_scope()
    {
        using var h = await StartAsync();
        for (var i = 0; i < 7; i++) await h.AddLeadAsync("u1");
        await h.AddLeadAsync("u1", l => l.StageId = h.StageId(LeadStageCodes.Qualified));
        await h.AddLeadAsync("u2");

        var own = await h.Pipeline.GetBoardAsync(new LeadSearchQuery(), LeadScope.Own("u1"), 5);
        Assert.Equal(7, own.Columns.Count);
        var newCol = own.Columns.Single(c => c.Stage.Code == LeadStageCodes.New);
        Assert.Equal(7, newCol.Total);
        Assert.Equal(5, newCol.Items.Count); // limited to perColumn, total stays true
        Assert.Equal(1, own.Columns.Single(c => c.Stage.Code == LeadStageCodes.Qualified).Total);

        var all = await h.Pipeline.GetBoardAsync(new LeadSearchQuery(), LeadScope.All("boss"), 5);
        Assert.Equal(8, all.Columns.Single(c => c.Stage.Code == LeadStageCodes.New).Total);

        var none = await h.Pipeline.GetBoardAsync(new LeadSearchQuery(), LeadScope.None("x"), 5);
        Assert.All(none.Columns, c => Assert.Equal(0, c.Total));

        var retired = await h.Db.LeadStages.FirstAsync(s => s.Code == LeadStageCodes.SiteVisit);
        retired.IsActive = false;
        await h.Db.SaveChangesAsync();
        Assert.Equal(6, (await h.Pipeline.GetBoardAsync(new LeadSearchQuery(), LeadScope.All("boss"), 5)).Columns.Count);
    }

    // ================================================================ ACTIVITY (append-only)

    [Fact]
    public async Task Activity_rows_cannot_be_edited_or_deleted_except_for_the_anonymization_switch()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var row = await h.Activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Note, Body = "original", ActorUserId = "u1" });

        row.Body = "tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
        h.Db.ChangeTracker.Clear();
        Assert.Equal("original", (await h.Db.LeadActivities.AsNoTracking().FirstAsync(a => a.Id == row.Id)).Body);

        var tracked = await h.Db.LeadActivities.FirstAsync(a => a.Id == row.Id);
        h.Db.LeadActivities.Remove(tracked);
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
        h.Db.ChangeTracker.Clear();
        Assert.True(await h.Db.LeadActivities.AnyAsync(a => a.Id == row.Id));

        // only the anonymization service flips this switch
        h.Db.AllowLeadActivityRewrite = true;
        try
        {
            var again = await h.Db.LeadActivities.FirstAsync(a => a.Id == row.Id);
            again.Body = "[removed]";
            await h.Db.SaveChangesAsync();
        }
        finally { h.Db.AllowLeadActivityRewrite = false; }
        Assert.Equal("[removed]", (await h.Db.LeadActivities.AsNoTracking().FirstAsync(a => a.Id == row.Id)).Body);
    }

    [Fact]
    public async Task Timeline_is_appended_in_order_and_manual_logging_rejects_system_types_and_foreign_leads()
    {
        using var h = await StartAsync();
        var mine = await h.AddLeadAsync("u1");
        var theirs = await h.AddLeadAsync("u2");
        var scope = LeadScope.Own("u1");
        var t0 = DateTime.UtcNow.AddMinutes(-20);

        Assert.True((await h.Activities.LogAsync(new LeadActivityRequest { LeadId = mine.Id, Type = LeadActivityType.Call, Body = "first", ActorUserId = "u1", OccurredAtUtc = t0 }, scope)).Success);
        Assert.True((await h.Activities.LogAsync(new LeadActivityRequest { LeadId = mine.Id, Type = LeadActivityType.Note, Body = "second", ActorUserId = "u1", OccurredAtUtc = t0.AddMinutes(5) }, scope)).Success);

        // a person cannot forge stage changes, escalations or system rows
        Assert.False((await h.Activities.LogAsync(new LeadActivityRequest { LeadId = mine.Id, Type = LeadActivityType.StageChanged, ActorUserId = "u1" }, scope)).Success);
        Assert.False((await h.Activities.LogAsync(new LeadActivityRequest { LeadId = mine.Id, Type = LeadActivityType.Escalated, ActorUserId = "u1" }, scope)).Success);
        Assert.False((await h.Activities.LogAsync(new LeadActivityRequest { LeadId = mine.Id, Type = LeadActivityType.Note, IsSystem = true, ActorUserId = "u1" }, scope)).Success);

        // a lead outside the scope behaves like a missing lead, for write and read
        var denied = await h.Activities.LogAsync(new LeadActivityRequest { LeadId = theirs.Id, Type = LeadActivityType.Note, Body = "x", ActorUserId = "u1" }, scope);
        Assert.Equal("leads.err.notFound", denied.ErrorKey);
        Assert.Empty(await h.Activities.ListAsync(theirs.Id, scope));

        var list = await h.Activities.ListAsync(mine.Id, scope);
        Assert.Equal(new[] { "second", "first" }, list.Where(a => a.Type is LeadActivityType.Call or LeadActivityType.Note).Select(a => a.Body));
    }

    [Fact]
    public async Task First_response_is_set_once_by_a_person_but_not_by_notes_or_system_rows()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var scope = LeadScope.Own("u1");
        var t0 = DateTime.UtcNow.AddMinutes(-30);

        await h.Activities.LogAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Note, ActorUserId = "u1", OccurredAtUtc = t0 }, scope);
        Assert.Null((await h.ReloadAsync(lead.Id)).FirstResponseAt);

        await h.Activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Call, IsSystem = true, OccurredAtUtc = t0 });
        Assert.Null((await h.ReloadAsync(lead.Id)).FirstResponseAt);

        await h.Activities.AddAsync(new LeadActivityRequest
        {
            LeadId = lead.Id, Type = LeadActivityType.EmailInbound, Direction = LeadActivityDirection.Inbound, OccurredAtUtc = t0
        });
        Assert.Null((await h.ReloadAsync(lead.Id)).FirstResponseAt);

        var firstCall = t0.AddMinutes(5);
        await h.Activities.LogAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Call, ActorUserId = "u1", OccurredAtUtc = firstCall }, scope);
        await h.Activities.LogAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Meeting, ActorUserId = "u1", OccurredAtUtc = firstCall.AddMinutes(10) }, scope);
        Assert.Equal(firstCall, (await h.ReloadAsync(lead.Id)).FirstResponseAt);
    }

    [Fact]
    public async Task Passive_system_rows_do_not_count_as_lead_activity()
    {
        using var h = await StartAsync();
        var old = DateTime.UtcNow.AddDays(-9);
        var lead = await h.AddLeadAsync("u1", l => l.LastActivityAt = old);

        await h.Activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.StaleAlert, IsSystem = true });
        await h.Activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.SlaBreached, IsSystem = true });
        await h.Activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.ScoreChanged, IsSystem = true });
        Assert.True((await h.ReloadAsync(lead.Id)).LastActivityAt <= old.AddSeconds(1));

        await h.Activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Call, ActorUserId = "u1" });
        Assert.True((await h.ReloadAsync(lead.Id)).LastActivityAt > DateTime.UtcNow.AddMinutes(-1));
    }

    // ================================================================ TASKS and background jobs

    [Fact]
    public async Task Task_lifecycle_complete_reopen_cancel_keeps_the_next_follow_up_in_step()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var scope = LeadScope.Own("u1");
        var soon = DateTime.UtcNow.AddHours(5);
        var later = DateTime.UtcNow.AddDays(2);

        await h.Tasks.CreateAsync(TaskInput(lead.Id, later), scope, "u1");
        await h.Tasks.CreateAsync(TaskInput(lead.Id, soon), scope, "u1");
        var tasks = await h.Db.LeadTasks.AsNoTracking().OrderBy(t => t.DueAt).ToListAsync();
        Assert.Equal(soon, (await h.ReloadAsync(lead.Id)).NextFollowUpAt);

        Assert.True((await h.Tasks.CompleteAsync(tasks[0].Id, "done", scope, "u1")).Success);
        Assert.True((await h.Tasks.CompleteAsync(tasks[0].Id, "again", scope, "u1")).Success); // idempotent
        Assert.Equal(later, (await h.ReloadAsync(lead.Id)).NextFollowUpAt);
        Assert.Equal(1, await h.Db.LeadActivities.CountAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.TaskCompleted));

        Assert.True((await h.Tasks.ReopenAsync(tasks[0].Id, scope, "u1")).Success);
        Assert.Equal(soon, (await h.ReloadAsync(lead.Id)).NextFollowUpAt);

        Assert.True((await h.Tasks.CancelAsync(tasks[0].Id, scope, "u1")).Success);
        Assert.Equal("leads.tasks.err.notOpen", (await h.Tasks.CompleteAsync(tasks[0].Id, null, scope, "u1")).ErrorKey);
        Assert.Equal(later, (await h.ReloadAsync(lead.Id)).NextFollowUpAt);

        Assert.True((await h.Tasks.DeleteAsync(tasks[1].Id, scope, "u1")).Success);
        Assert.Null((await h.ReloadAsync(lead.Id)).NextFollowUpAt);
    }

    [Fact]
    public async Task Moving_a_task_re_arms_its_reminder_and_overdue_alert()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var scope = LeadScope.Own("u1");
        var now = DateTime.UtcNow;
        await h.Tasks.CreateAsync(TaskInput(lead.Id, now.AddMinutes(-5)), scope, "u1");

        // already due at creation: only the overdue alert applies, never a "due soon" reminder on top of it
        Assert.Equal(0, await h.Tasks.ProcessRemindersAsync(now));
        Assert.Equal(1, await h.Tasks.ProcessOverdueAsync(now));
        Assert.Equal(0, await h.Tasks.ProcessRemindersAsync(now));
        Assert.Equal(0, await h.Tasks.ProcessOverdueAsync(now));

        var task = await h.Db.LeadTasks.AsNoTracking().SingleAsync();
        var newDue = now.AddMinutes(-2);
        Assert.True((await h.Tasks.UpdateAsync(task.Id, TaskInput(lead.Id, newDue), scope, "u1")).Success);

        // moved (still late): the overdue alert is re-armed, the reminder stays suppressed
        Assert.Equal(0, await h.Tasks.ProcessRemindersAsync(now));
        Assert.Equal(1, await h.Tasks.ProcessOverdueAsync(now));

        // an unchanged edit does not re-arm
        Assert.True((await h.Tasks.UpdateAsync(task.Id, TaskInput(lead.Id, newDue), scope, "u1")).Success);
        Assert.Equal(0, await h.Tasks.ProcessRemindersAsync(now));
        Assert.Equal(0, await h.Tasks.ProcessOverdueAsync(now));
    }

    [Fact]
    public async Task Reminders_skip_finished_tasks_and_very_old_ones_and_overdue_skips_finished_tasks()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var now = DateTime.UtcNow;
        h.Db.LeadTasks.AddRange(
            new LeadTask { LeadId = lead.Id, Title = "cancelled", DueAt = now.AddMinutes(-3), ReminderMinutesBefore = 0, AssignedToUserId = "u1", Status = LeadTaskStatus.Cancelled },
            new LeadTask { LeadId = lead.Id, Title = "done", DueAt = now.AddMinutes(-3), ReminderMinutesBefore = 0, AssignedToUserId = "u1", Status = LeadTaskStatus.Done },
            new LeadTask { LeadId = lead.Id, Title = "ancient", DueAt = now.AddDays(-4), ReminderMinutesBefore = 0, AssignedToUserId = "u1" },
            new LeadTask { LeadId = lead.Id, Title = "future", DueAt = now.AddDays(1), ReminderMinutesBefore = 30, AssignedToUserId = "u1" });
        await h.Db.SaveChangesAsync();

        Assert.Equal(0, await h.Tasks.ProcessRemindersAsync(now));
        // the ancient task was claimed (stamped) so it never loops, yet no reminder is sent for something days late
        Assert.DoesNotContain(h.Notes.Calls, c => c.Kind == LeadNotificationKind.TaskReminder);
        Assert.NotNull((await h.Db.LeadTasks.AsNoTracking().SingleAsync(t => t.Title == "ancient")).ReminderSentAt);
        Assert.Null((await h.Db.LeadTasks.AsNoTracking().SingleAsync(t => t.Title == "future")).ReminderSentAt);

        Assert.Equal(1, await h.Tasks.ProcessOverdueAsync(now)); // only the ancient open task
        Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.TaskOverdue));
    }

    [Fact]
    public async Task Reminder_job_skips_the_cycle_while_another_instance_holds_the_lock_and_stays_idempotent_afterwards()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        h.Db.LeadTasks.Add(new LeadTask { LeadId = lead.Id, Title = "ring", DueAt = DateTime.UtcNow.AddMinutes(-1), ReminderMinutesBefore = 0, AssignedToUserId = "u1" });
        await h.Db.SaveChangesAsync();

        var jobLock = new InMemoryJobLock();
        var tracker = new JobRunTracker();
        var runner = new BackgroundJobRunner(jobLock, tracker, NullLogger<BackgroundJobRunner>.Instance);
        var job = new LeadTaskReminderService(h.Factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<LeadTaskReminderService>.Instance, runner);

        await using (var held = await jobLock.TryAcquireAsync(LeadTaskReminderService.JobName, TimeSpan.Zero))
        {
            Assert.NotNull(held);
            Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
            Assert.Equal(JobRunStatus.SkippedLockHeld, tracker.Snapshot().Single(r => r.Name == LeadTaskReminderService.JobName).Status);
            var skipped = await h.Db.LeadTasks.AsNoTracking().SingleAsync();
            Assert.Null(skipped.ReminderSentAt);
            Assert.Null(skipped.OverdueNotifiedAt);
        }

        Assert.True(await job.RunOnceAsync(CancellationToken.None) >= 1);
        var done = await h.Db.LeadTasks.AsNoTracking().SingleAsync();
        Assert.NotNull(done.ReminderSentAt);
        Assert.NotNull(done.OverdueNotifiedAt);

        // a second run finds nothing to do and releases the lock again
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
        var again = await jobLock.TryAcquireAsync(LeadTaskReminderService.JobName, TimeSpan.Zero);
        Assert.NotNull(again);
        await again!.DisposeAsync();
    }

    [Fact]
    public async Task Sla_monitor_job_is_lock_guarded_and_does_nothing_while_sla_and_stale_are_off()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1", l => { l.SlaDueAt = DateTime.UtcNow.AddHours(-2); l.LastActivityAt = DateTime.UtcNow.AddDays(-30); });
        var jobLock = new InMemoryJobLock();
        var tracker = new JobRunTracker();
        var runner = new BackgroundJobRunner(jobLock, tracker, NullLogger<BackgroundJobRunner>.Instance);
        var job = new LeadSlaMonitorService(h.Factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<LeadSlaMonitorService>.Instance, runner);

        // defaults: SLA 0, stale 0 -> nothing happens even though the lead is late and quiet
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
        var untouched = await h.ReloadAsync(lead.Id);
        Assert.Null(untouched.SlaBreachedNotifiedAt);
        Assert.Null(untouched.StaleNotifiedAt);

        await h.SetSettingsAsync(s => { s.SlaMinutes = 15; s.StaleDays = 7; });
        await using (var held = await jobLock.TryAcquireAsync(LeadSlaMonitorService.JobName, TimeSpan.Zero))
        {
            Assert.NotNull(held);
            Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
            Assert.Null((await h.ReloadAsync(lead.Id)).SlaBreachedNotifiedAt);
        }

        Assert.True(await job.RunOnceAsync(CancellationToken.None) >= 2);
        var processed = await h.ReloadAsync(lead.Id);
        Assert.NotNull(processed.SlaBreachedNotifiedAt);
        Assert.NotNull(processed.StaleNotifiedAt);
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
    }

    // ================================================================ SLA

    [Fact]
    public async Task Sla_due_date_follows_the_setting_and_a_negative_value_turns_it_off()
    {
        using var h = await StartAsync();
        var t = DateTime.UtcNow;
        Assert.Null(await h.Sla.ComputeSlaDueAsync(t));

        await h.SetSettingsAsync(s => s.SlaMinutes = 45);
        Assert.Equal(t.AddMinutes(45), await h.Sla.ComputeSlaDueAsync(t));

        await h.SetSettingsAsync(s => s.SlaMinutes = -10); // negative values are clamped to off
        Assert.Null(await h.Sla.ComputeSlaDueAsync(t));
    }

    [Fact]
    public async Task Sla_breach_without_escalation_notifies_the_owner_once_and_never_escalates()
    {
        using var h = await StartAsync();
        var now = DateTime.UtcNow;
        var late = await h.AddLeadAsync("u1", l => l.SlaDueAt = now.AddHours(-3));
        var notYet = await h.AddLeadAsync("u1", l => l.SlaDueAt = now.AddMinutes(20));

        await h.SetSettingsAsync(s => { s.SlaMinutes = 15; s.SlaEscalationMinutes = 0; s.EscalationUserId = "boss"; });

        Assert.Equal(1, await h.Sla.ProcessSlaAsync(now));
        Assert.Equal(1, await h.Sla.ProcessSlaAsync(now.AddHours(5))); // the second lead breaches later; the first never repeats
        Assert.Equal(0, await h.Sla.ProcessSlaAsync(now.AddHours(9)));

        Assert.DoesNotContain(h.Notes.Calls, c => c.Kind == LeadNotificationKind.SlaEscalation);
        Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.SlaBreach && c.LeadId == late.Id));
        Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.SlaBreach && c.LeadId == notYet.Id));
        Assert.Null((await h.ReloadAsync(late.Id)).SlaEscalatedAt);
    }

    [Fact]
    public async Task Sla_is_satisfied_by_a_human_first_response_and_ignored_for_closed_leads()
    {
        using var h = await StartAsync();
        var now = DateTime.UtcNow;
        var answeredInTime = await h.AddLeadAsync("u1", l => l.SlaDueAt = now.AddMinutes(-30));
        var wonLead = await h.AddLeadAsync("u1", l => { l.SlaDueAt = now.AddMinutes(-30); l.StageId = h.StageId(LeadStageCodes.Won); l.IsClosed = true; });
        await h.SetSettingsAsync(s => { s.SlaMinutes = 15; s.SlaEscalationMinutes = 5; s.EscalationUserId = "boss"; });

        await h.Activities.LogAsync(new LeadActivityRequest { LeadId = answeredInTime.Id, Type = LeadActivityType.Call, ActorUserId = "u1" }, LeadScope.Own("u1"));

        Assert.Equal(0, await h.Sla.ProcessSlaAsync(now));
        Assert.Empty(h.Notes.Calls);
        Assert.False(await h.Db.LeadActivities.AnyAsync(a => a.LeadId == answeredInTime.Id && a.Type == LeadActivityType.SlaBreached));
        Assert.False(await h.Db.LeadActivities.AnyAsync(a => a.LeadId == wonLead.Id));
    }

    [Fact]
    public async Task Sla_escalation_waits_for_its_delay_and_goes_only_to_the_configured_recipient()
    {
        using var h = await StartAsync();
        var now = DateTime.UtcNow;
        var lead = await h.AddLeadAsync("u1", l => l.SlaDueAt = now.AddMinutes(-4));
        await h.SetSettingsAsync(s => { s.SlaMinutes = 15; s.SlaEscalationMinutes = 10; s.EscalationUserId = "boss"; });

        // 4 minutes late: breach only
        Assert.Equal(1, await h.Sla.ProcessSlaAsync(now));
        Assert.DoesNotContain(h.Notes.Calls, c => c.Kind == LeadNotificationKind.SlaEscalation);

        // 11 minutes late: escalates once, to the boss and nobody else
        Assert.Equal(1, await h.Sla.ProcessSlaAsync(now.AddMinutes(7)));
        Assert.Equal(0, await h.Sla.ProcessSlaAsync(now.AddMinutes(60)));
        var escalation = Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.SlaEscalation));
        Assert.Equal(new[] { "boss" }, escalation.To);
        Assert.NotNull((await h.ReloadAsync(lead.Id)).SlaEscalatedAt);
    }

    [Fact]
    public async Task Sla_escalation_without_any_recipient_is_claimed_not_retried_and_not_announced()
    {
        using var h = await StartAsync();
        var now = DateTime.UtcNow;
        var lead = await h.AddLeadAsync("u1", l => l.SlaDueAt = now.AddHours(-2));
        await h.SetSettingsAsync(s => { s.SlaMinutes = 15; s.SlaEscalationMinutes = 10; s.EscalationUserId = null; });

        Assert.Equal(1, await h.Sla.ProcessSlaAsync(now)); // breach
        Assert.Equal(0, await h.Sla.ProcessSlaAsync(now)); // nobody to escalate to: nothing announced
        Assert.Equal(0, await h.Sla.ProcessSlaAsync(now.AddDays(1)));
        Assert.DoesNotContain(h.Notes.Calls, c => c.Kind == LeadNotificationKind.SlaEscalation);
        Assert.False(await h.Db.LeadActivities.AnyAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.Escalated));
    }

    [Fact]
    public async Task Stale_alerts_skip_closed_leads_recent_leads_and_write_one_system_row()
    {
        using var h = await StartAsync();
        var now = DateTime.UtcNow;
        var stale = await h.AddLeadAsync("u1", l => l.LastActivityAt = now.AddDays(-10));
        var fresh = await h.AddLeadAsync("u1", l => l.LastActivityAt = now.AddDays(-1));
        var closed = await h.AddLeadAsync("u1", l => { l.LastActivityAt = now.AddDays(-50); l.StageId = h.StageId(LeadStageCodes.Lost); l.IsClosed = true; });
        await h.SetSettingsAsync(s => s.StaleDays = 7);

        Assert.Equal(1, await h.Sla.ProcessStaleAsync(now));
        Assert.Equal(0, await h.Sla.ProcessStaleAsync(now));

        var row = await h.Db.LeadActivities.AsNoTracking().SingleAsync(a => a.LeadId == stale.Id && a.Type == LeadActivityType.StaleAlert);
        Assert.True(row.IsSystem);
        Assert.False(await h.Db.LeadActivities.AnyAsync(a => a.LeadId == fresh.Id || a.LeadId == closed.Id));
        Assert.All(h.Notes.Calls, c => Assert.Equal(stale.Id, c.LeadId));
    }

    // ================================================================ SCORING

    [Fact]
    public async Task Stage_move_through_the_real_pipeline_triggers_stage_rules_and_threshold_changes_move_the_temperature()
    {
        using var h = await StartAsync();
        h.Db.LeadScoreRules.Add(new LeadScoreRule { NameEn = "Qualified bonus", Condition = LeadScoreCondition.StageIs, Param = LeadStageCodes.Qualified, Points = 35 });
        await h.Db.SaveChangesAsync();
        var lead = await h.AddLeadAsync("u1");
        Assert.Equal(0, (await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Created)).Score);

        await h.Pipeline.MoveToStageAsync(lead.Id, h.StageId(LeadStageCodes.Qualified), null, null, LeadScope.Own("u1"), "u1");
        var qualified = await h.ReloadAsync(lead.Id);
        Assert.Equal(35, qualified.Score);
        Assert.Equal(LeadTemperature.Warm, qualified.Temperature); // default warm threshold is 30

        // leaving the stage removes the points again: the score is a pure function of the current state
        await h.Pipeline.MoveToStageAsync(lead.Id, h.StageId(LeadStageCodes.Contacted), null, null, LeadScope.Own("u1"), "u1");
        var back = await h.ReloadAsync(lead.Id);
        Assert.Equal(0, back.Score);
        Assert.Equal(LeadTemperature.Cold, back.Temperature);

        await h.Pipeline.MoveToStageAsync(lead.Id, h.StageId(LeadStageCodes.Qualified), null, null, LeadScope.Own("u1"), "u1");
        await h.SetSettingsAsync(s => { s.WarmScoreThreshold = 10; s.HotScoreThreshold = 30; });
        await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Recompute);
        Assert.Equal(LeadTemperature.Hot, (await h.ReloadAsync(lead.Id)).Temperature);
    }

    [Fact]
    public async Task Score_is_clamped_to_zero_and_one_hundred_and_negative_rules_apply()
    {
        using var h = await StartAsync();
        h.Db.LeadScoreRules.AddRange(
            new LeadScoreRule { NameEn = "Phone", Condition = LeadScoreCondition.HasPhone, Points = 70 },
            new LeadScoreRule { NameEn = "Email", Condition = LeadScoreCondition.HasEmail, Points = 70 },
            new LeadScoreRule { NameEn = "Spammy", Condition = LeadScoreCondition.MessageContains, Param = "crypto; casino", Points = -40 });
        await h.Db.SaveChangesAsync();

        var capped = await h.AddLeadAsync("u1", l => { l.Email = "x@example.test"; l.NormalizedEmail = "x@example.test"; });
        Assert.Equal(100, (await h.Scoring.ScoreAsync(capped.Id, LeadScoreTrigger.Created)).Score);

        var spam = await h.AddLeadAsync("u1", l => { l.NormalizedPhone = null; l.Phone = null; l.Message = "Join our CASINO now"; l.NormalizedEmail = "y@example.test"; l.Email = "y@example.test"; });
        var result = await h.Scoring.ScoreAsync(spam.Id, LeadScoreTrigger.Created);
        Assert.Equal(30, result.Score); // 70 (email) - 40 (spam words)

        var onlySpam = await h.AddLeadAsync("u1", l => { l.NormalizedPhone = null; l.Phone = null; l.Message = "crypto"; });
        var floor = await h.Scoring.ScoreAsync(onlySpam.Id, LeadScoreTrigger.Created);
        Assert.Equal(0, floor.Score);
        Assert.Equal(LeadTemperature.Cold, floor.Temperature);
    }

    [Fact]
    public async Task Score_changes_are_logged_and_a_manual_override_survives_stage_moves()
    {
        using var h = await StartAsync();
        h.Db.LeadScoreRules.Add(new LeadScoreRule { NameEn = "Phone", Condition = LeadScoreCondition.HasPhone, Points = 20 });
        await h.Db.SaveChangesAsync();
        var lead = await h.AddLeadAsync("u1");
        var scope = LeadScope.Own("u1");

        await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Created);
        var scoreRow = await h.Db.LeadActivities.AsNoTracking().SingleAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.ScoreChanged);
        Assert.NotNull(scoreRow.DataJson);

        Assert.True((await h.Scoring.SetManualAsync(lead.Id, 95, null, false, scope, "u1")).Success);
        await h.Pipeline.MoveToStageAsync(lead.Id, h.StageId(LeadStageCodes.Contacted), null, null, scope, "u1");
        await h.Scoring.RecomputeAllAsync();
        var manual = await h.ReloadAsync(lead.Id);
        Assert.True(manual.ScoreIsManual);
        Assert.Equal(95, manual.Score);
        Assert.Equal(LeadTemperature.Hot, manual.Temperature);

        // clearing the override returns to the engine value
        Assert.True((await h.Scoring.SetManualAsync(lead.Id, null, null, true, scope, "u1")).Success);
        Assert.Equal(20, (await h.ReloadAsync(lead.Id)).Score);
    }

    [Fact]
    public async Task Recompute_all_only_changes_open_automatic_leads()
    {
        using var h = await StartAsync();
        var open = await h.AddLeadAsync("u1");
        var closed = await h.AddLeadAsync("u1", l => { l.StageId = h.StageId(LeadStageCodes.Lost); l.IsClosed = true; });
        h.Db.LeadScoreRules.Add(new LeadScoreRule { NameEn = "Phone", Condition = LeadScoreCondition.HasPhone, Points = 25 });
        await h.Db.SaveChangesAsync();

        Assert.Equal(1, await h.Scoring.RecomputeAllAsync());
        Assert.Equal(25, (await h.ReloadAsync(open.Id)).Score);
        Assert.Equal(0, (await h.ReloadAsync(closed.Id)).Score);
        Assert.Equal(0, await h.Scoring.RecomputeAllAsync()); // idempotent
    }

    // ================================================================ REPORTS (seeded numbers + scope)

    private sealed record Seed(Lead L1, Lead L2, Lead L3, Lead L4, Lead L5, Lead L6, Lead Merged);

    /// <summary>
    /// u1: L1 open (source A, campaign spring), L2 won 5000 (A, spring), L3 lost (B).
    /// u2: L4 won 3000 (B), L5 lost (B). Unassigned: L6 open 40 days old (A). Plus a merged-away duplicate that must never count.
    /// </summary>
    private static async Task<Seed> SeedReportDataAsync(Harness h)
    {
        var a = h.Sources[0];
        var b = h.Sources[1];
        var now = DateTime.UtcNow;
        var l1 = await h.AddLeadAsync("u1", l => { l.SourceId = a.Id; l.UtmCampaign = "spring"; l.CreatedAt = now.AddDays(-2); l.ExpectedValue = 100m; });
        var l2 = await h.AddLeadAsync("u1", l =>
        {
            l.SourceId = a.Id; l.UtmCampaign = "spring"; l.CreatedAt = now.AddDays(-5); l.StageId = h.StageId(LeadStageCodes.Won);
            l.IsClosed = true; l.ClosedAt = now.AddDays(-1); l.ExpectedValue = 5000m;
        });
        var l3 = await h.AddLeadAsync("u1", l =>
        {
            l.SourceId = b.Id; l.CreatedAt = now.AddDays(-6); l.StageId = h.StageId(LeadStageCodes.Lost); l.IsClosed = true;
            l.ClosedAt = now.AddDays(-2); l.LostReasonId = h.Reason.Id;
        });
        var l4 = await h.AddLeadAsync("u2", l =>
        {
            l.SourceId = b.Id; l.CreatedAt = now.AddDays(-7); l.StageId = h.StageId(LeadStageCodes.Won);
            l.IsClosed = true; l.ClosedAt = now.AddDays(-3); l.ExpectedValue = 3000m;
        });
        var l5 = await h.AddLeadAsync("u2", l =>
        {
            l.SourceId = b.Id; l.CreatedAt = now.AddDays(-8); l.StageId = h.StageId(LeadStageCodes.Lost); l.IsClosed = true;
            l.ClosedAt = now.AddDays(-4); l.LostReasonId = h.Reason.Id;
        });
        var l6 = await h.AddLeadAsync(null, l => { l.SourceId = a.Id; l.CreatedAt = now.AddDays(-40); });
        var merged = await h.AddLeadAsync("u1", l => { l.SourceId = a.Id; l.MergedIntoLeadId = l1.Id; l.MergedAt = now; });
        return new Seed(l1, l2, l3, l4, l5, l6, merged);
    }

    [Fact]
    public async Task Summary_numbers_match_the_seeded_data_and_exclude_merged_duplicates()
    {
        using var h = await StartAsync();
        await SeedReportDataAsync(h);

        var s = await h.Reports.GetSummaryAsync(new LeadReportFilter(), LeadScope.All("boss"));
        Assert.Equal(6, s.Total);
        Assert.Equal(2, s.Open);
        Assert.Equal(2, s.Won);
        Assert.Equal(2, s.Lost);
        Assert.Equal(1, s.Unassigned);
        Assert.Equal(8000m, s.WonValue);
        Assert.Equal(50m, s.WinRate);
        Assert.Equal(5, s.NewInPeriod); // default window is the last 30 days: the 40 day old lead is outside
    }

    [Fact]
    public async Task Own_and_team_scopes_see_only_their_slice_in_every_report()
    {
        using var h = await StartAsync();
        await SeedReportDataAsync(h);
        var filter = new LeadReportFilter();
        var own = LeadScope.Own("u1");
        var team = new LeadScope(LeadScopeLevel.Team, "u1", new[] { "u2" }, Array.Empty<int>());

        var ownSummary = await h.Reports.GetSummaryAsync(filter, own);
        Assert.Equal(3, ownSummary.Total); // the merged duplicate (owned by u1) is hidden
        Assert.Equal(1, ownSummary.Open);
        Assert.Equal(1, ownSummary.Won);
        Assert.Equal(1, ownSummary.Lost);
        Assert.Equal(5000m, ownSummary.WonValue);
        Assert.Equal(0, ownSummary.Unassigned);

        var teamSummary = await h.Reports.GetSummaryAsync(filter, team);
        Assert.Equal(5, teamSummary.Total);
        Assert.Equal(2, teamSummary.Won);
        Assert.Equal(8000m, teamSummary.WonValue);
        Assert.Equal(0, teamSummary.Unassigned); // L6 has no owner and no team: outside the team scope

        var agentRows = await h.Reports.GetConversionAsync(LeadReportDimension.Agent, filter, own);
        Assert.Single(agentRows);
        Assert.Equal("u1", agentRows[0].Key);

        Assert.Equal(1, Assert.Single(await h.Reports.GetLostReasonsAsync(filter, own)).Count);
        Assert.Equal(2, Assert.Single(await h.Reports.GetLostReasonsAsync(filter, LeadScope.All("boss"))).Count);

        var ownFunnel = await h.Reports.GetFunnelAsync(filter, own);
        Assert.Equal(1, ownFunnel.Single(r => r.StageId == h.StageId(LeadStageCodes.Won)).Count);
        Assert.Equal(1, ownFunnel.Single(r => r.StageId == h.StageId(LeadStageCodes.New)).Count);

        var response = await h.Reports.GetResponseTimeAsync(filter, LeadScope.None("nobody"));
        Assert.Equal(0, response.Measured);
        Assert.Empty(await h.Reports.GetAgingAsync(filter, LeadScope.None("nobody")));
    }

    [Fact]
    public async Task Conversion_by_source_agent_and_campaign_matches_the_seeded_data()
    {
        using var h = await StartAsync();
        await SeedReportDataAsync(h);
        var filter = new LeadReportFilter();
        var all = LeadScope.All("boss");

        var bySource = await h.Reports.GetConversionAsync(LeadReportDimension.Source, filter, all);
        var a = bySource.Single(r => r.Key == h.Sources[0].Id.ToString());
        var b = bySource.Single(r => r.Key == h.Sources[1].Id.ToString());
        Assert.Equal((3, 1, 0, 2, 5000m), (a.Total, a.Won, a.Lost, a.Open, a.WonValue));
        Assert.Equal((3, 1, 2, 0, 3000m), (b.Total, b.Won, b.Lost, b.Open, b.WonValue));
        Assert.Equal(6, bySource.Sum(r => r.Total));

        var byAgent = await h.Reports.GetConversionAsync(LeadReportDimension.Agent, filter, all);
        Assert.Equal(3, byAgent.Single(r => r.Key == "u1").Total);
        Assert.Equal(2, byAgent.Single(r => r.Key == "u2").Total);
        Assert.Equal(1, byAgent.Single(r => r.Key == string.Empty).Total); // unassigned bucket
        Assert.Equal(1, byAgent.Single(r => r.Key == "u2").Won);

        var byCampaign = await h.Reports.GetConversionAsync(LeadReportDimension.Campaign, filter, all);
        var spring = byCampaign.Single(r => r.Key == "spring");
        Assert.Equal((2, 1, 1), (spring.Total, spring.Won, spring.Open));
        Assert.Equal(4, byCampaign.Single(r => r.Key == string.Empty).Total);
    }

    [Fact]
    public async Task Report_filters_narrow_by_date_source_owner_and_campaign()
    {
        using var h = await StartAsync();
        await SeedReportDataAsync(h);
        var all = LeadScope.All("boss");
        var now = DateTime.UtcNow;

        var lastTen = await h.Reports.GetSummaryAsync(new LeadReportFilter(FromUtc: now.AddDays(-10)), all);
        Assert.Equal(5, lastTen.Total);
        Assert.Equal(5, lastTen.NewInPeriod);

        var oldOnly = await h.Reports.GetSummaryAsync(new LeadReportFilter(ToUtc: now.AddDays(-30)), all);
        Assert.Equal(1, oldOnly.Total);
        Assert.Equal(1, oldOnly.Unassigned);

        Assert.Equal(3, (await h.Reports.GetSummaryAsync(new LeadReportFilter(SourceId: h.Sources[1].Id), all)).Total);
        Assert.Equal(2, (await h.Reports.GetSummaryAsync(new LeadReportFilter(OwnerUserId: "u2"), all)).Total);
        Assert.Equal(2, (await h.Reports.GetSummaryAsync(new LeadReportFilter(Campaign: " spring "), all)).Total);

        // a filter can never widen the scope
        Assert.Equal(0, (await h.Reports.GetSummaryAsync(new LeadReportFilter(OwnerUserId: "u2"), LeadScope.Own("u1"))).Total);
    }

    [Fact]
    public async Task Funnel_and_reasons_reflect_real_pipeline_moves()
    {
        using var h = await StartAsync();
        var scope = LeadScope.All("boss");
        var won = await h.AddLeadAsync("u1");
        var lost = await h.AddLeadAsync("u1");
        await h.AddLeadAsync("u1");

        await h.Pipeline.MoveToStageAsync(won.Id, h.StageId(LeadStageCodes.Contacted), null, null, scope, "boss");
        await h.Pipeline.MoveToStageAsync(won.Id, h.StageId(LeadStageCodes.Won), null, null, scope, "boss");
        await h.Pipeline.MoveToStageAsync(lost.Id, h.StageId(LeadStageCodes.Contacted), null, null, scope, "boss");
        await h.Pipeline.MoveToStageAsync(lost.Id, h.StageId(LeadStageCodes.Lost), h.Reason.Id, null, scope, "boss");

        var funnel = await h.Reports.GetFunnelAsync(new LeadReportFilter(), scope);
        Assert.Equal(3, funnel.First(r => r.StageId == h.StageId(LeadStageCodes.New)).Reached);
        Assert.Equal(2, funnel.First(r => r.StageId == h.StageId(LeadStageCodes.Contacted)).Reached);
        Assert.Equal(1, funnel.First(r => r.StageId == h.StageId(LeadStageCodes.Won)).Count);
        Assert.Equal(1, funnel.First(r => r.StageId == h.StageId(LeadStageCodes.Lost)).Count);
        Assert.Equal(1, funnel.First(r => r.StageId == h.StageId(LeadStageCodes.New)).Count);

        var reasons = Assert.Single(await h.Reports.GetLostReasonsAsync(new LeadReportFilter(), scope));
        Assert.Equal(h.Reason.Id, reasons.ReasonId);
        Assert.Equal(100m, reasons.Share);
    }

    [Fact]
    public async Task Forecast_and_aging_are_scoped_and_ignore_closed_and_merged_leads()
    {
        using var h = await StartAsync();
        await SeedReportDataAsync(h);
        var qualified = await h.Db.LeadStages.FirstAsync(s => s.Code == LeadStageCodes.Qualified);
        qualified.WinProbability = 50;
        await h.Db.SaveChangesAsync();
        await h.AddLeadAsync("u1", l => { l.StageId = qualified.Id; l.ExpectedValue = 2000m; l.CreatedAt = DateTime.UtcNow.AddDays(-9); });
        await h.AddLeadAsync("u2", l => { l.StageId = qualified.Id; l.ExpectedValue = 4000m; });

        var ownForecast = await h.Reports.GetForecastAsync(new LeadReportFilter(), LeadScope.Own("u1"));
        var row = ownForecast.Single(r => r.StageId == qualified.Id);
        Assert.Equal((1, 2000m, 1000m), (row.Count, row.Value, row.WeightedValue));
        Assert.DoesNotContain(ownForecast, r => r.StageId == h.StageId(LeadStageCodes.Won) || r.StageId == h.StageId(LeadStageCodes.Lost));

        var allForecast = await h.Reports.GetForecastAsync(new LeadReportFilter(), LeadScope.All("boss"));
        Assert.Equal(2, allForecast.Single(r => r.StageId == qualified.Id).Count);
        Assert.Equal(3000m, allForecast.Single(r => r.StageId == qualified.Id).WeightedValue);

        // open leads for u1: L1 (new, 2 days) and the qualified lead (9 days); the merged duplicate and closed leads are not aged
        var ownAging = await h.Reports.GetAgingAsync(new LeadReportFilter(), LeadScope.Own("u1"));
        Assert.Equal(2, ownAging.Sum(b => b.Count));
        Assert.Equal(1, ownAging.Single(b => b.FromDays == 0).Count);
        Assert.Equal(1, ownAging.Single(b => b.FromDays == 8).Count);
    }
}
