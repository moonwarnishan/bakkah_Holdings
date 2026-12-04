using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Leads;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>LM3: tasks, my day, reminders, first-response SLA with escalation and stale alerts (real services, EF InMemory, fake notifier).</summary>
public class LeadTasksTests
{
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

    private sealed class Harness : IDisposable
    {
        public required BakkahWebFactory Factory { get; init; }
        public required IServiceScope Scope { get; init; }
        public required ApplicationDbContext Db { get; init; }
        public required RecordingNotifier Notes { get; init; }
        public required ILeadSettingsService Settings { get; init; }
        public required LeadTaskService Tasks { get; init; }
        public required LeadSlaService Sla { get; init; }
        public int SourceId { get; init; }
        public int StageId { get; init; }
        private int _n;

        public async Task<Lead> AddLeadAsync(string? owner, Action<Lead>? tweak = null)
        {
            var lead = new Lead
            {
                ReferenceNo = "LD-T-" + (++_n), Name = "Lead " + _n, OwnerUserId = owner, SourceId = SourceId, StageId = StageId,
                CreatedAt = DateTime.UtcNow
            };
            tweak?.Invoke(lead);
            Db.Leads.Add(lead);
            await Db.SaveChangesAsync();
            return lead;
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

        return new Harness
        {
            Factory = factory,
            Scope = scope,
            Db = db,
            Notes = notes,
            Settings = settings,
            Tasks = new LeadTaskService(db, activities, new OwnScopeVisibility(), new AllowAllPermissions(), notes, settings, NullLogger<LeadTaskService>.Instance),
            Sla = new LeadSlaService(db, settings, activities, notes, NullLogger<LeadSlaService>.Instance),
            SourceId = (await db.LeadSources.FirstAsync()).Id,
            StageId = (await db.LeadStages.FirstAsync(s => s.IsDefault)).Id
        };
    }

    private static LeadTaskInput Input(int leadId, DateTime due, int? reminder = 0) => new()
    {
        LeadId = leadId, Title = "Call back", DueAtUtc = due, ReminderMinutesBefore = reminder
    };

    [Fact]
    public async Task Tasks_follow_the_lead_scope_and_keep_next_follow_up_current()
    {
        using var h = await StartAsync();
        var mine = await h.AddLeadAsync("u1");
        var theirs = await h.AddLeadAsync("u2");
        var due = DateTime.UtcNow.AddDays(1);

        var created = await h.Tasks.CreateAsync(Input(mine.Id, due), LeadScope.Own("u1"), "u1");
        Assert.True(created.Success);
        Assert.Equal(due, (await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == mine.Id)).NextFollowUpAt);

        // a lead outside the scope behaves like a missing lead
        var denied = await h.Tasks.CreateAsync(Input(theirs.Id, due), LeadScope.Own("u1"), "u1");
        Assert.False(denied.Success);
        Assert.Equal("leads.err.notFound", denied.ErrorKey);

        var foreign = await h.Tasks.CreateAsync(Input(theirs.Id, due), LeadScope.Own("u2"), "u2");
        Assert.True(foreign.Success);
        var foreignTask = await h.Db.LeadTasks.AsNoTracking().FirstAsync(t => t.LeadId == theirs.Id);
        Assert.Null(await h.Tasks.GetAsync(foreignTask.Id, LeadScope.Own("u1")));
        Assert.Equal("leads.err.taskNotFound", (await h.Tasks.CompleteAsync(foreignTask.Id, null, LeadScope.Own("u1"), "u1")).ErrorKey);
        Assert.False((await h.Tasks.DeleteAsync(foreignTask.Id, LeadScope.Own("u1"), "u1")).Success);

        // my day only ever shows the signed-in user's tasks
        var day = await h.Tasks.GetMyDayAsync("u1", LeadScope.Own("u1"));
        Assert.Single(day.Upcoming.Concat(day.Today).Concat(day.Overdue));
        var other = await h.Tasks.GetMyDayAsync("u2", LeadScope.Own("u1"));
        Assert.Empty(other.Overdue.Concat(other.Today).Concat(other.Upcoming));

        var task = await h.Db.LeadTasks.AsNoTracking().FirstAsync(t => t.LeadId == mine.Id);
        Assert.True((await h.Tasks.CompleteAsync(task.Id, "done", LeadScope.Own("u1"), "u1")).Success);
        Assert.Null((await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == mine.Id)).NextFollowUpAt);
        Assert.Contains(await h.Db.LeadActivities.AsNoTracking().Where(a => a.LeadId == mine.Id).Select(a => a.Type).ToListAsync(),
            t => t == LeadActivityType.TaskCompleted);
    }

    [Fact]
    public async Task Invalid_input_and_unknown_assignees_are_rejected()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var scope = LeadScope.Own("u1");

        Assert.Equal("leads.tasks.err.titleRequired",
            (await h.Tasks.CreateAsync(new LeadTaskInput { LeadId = lead.Id, Title = "  ", DueAtUtc = DateTime.UtcNow.AddDays(1) }, scope, "u1")).ErrorKey);
        Assert.Equal("leads.tasks.err.dueInvalid", (await h.Tasks.CreateAsync(Input(lead.Id, DateTime.UtcNow.AddYears(20)), scope, "u1")).ErrorKey);
        Assert.Equal("leads.err.assigneeInvalid", (await h.Tasks.CreateAsync(new LeadTaskInput
        {
            LeadId = lead.Id, Title = "x", DueAtUtc = DateTime.UtcNow.AddDays(1), AssignedToUserId = "nobody"
        }, scope, "u1")).ErrorKey);
        Assert.Empty(h.Db.LeadTasks);
    }

    [Fact]
    public async Task Reminders_and_overdue_alerts_fire_once()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1");
        var now = DateTime.UtcNow;

        h.Db.LeadTasks.AddRange(
            new LeadTask { LeadId = lead.Id, Title = "due soon", DueAt = now.AddMinutes(5), ReminderMinutesBefore = 10, AssignedToUserId = "u1" },
            new LeadTask { LeadId = lead.Id, Title = "later", DueAt = now.AddDays(3), ReminderMinutesBefore = 60, AssignedToUserId = "u1" },
            new LeadTask { LeadId = lead.Id, Title = "no reminder", DueAt = now.AddMinutes(1), ReminderMinutesBefore = null, AssignedToUserId = "u1" },
            new LeadTask { LeadId = lead.Id, Title = "late", DueAt = now.AddHours(-2), ReminderMinutesBefore = null, AssignedToUserId = "u2" },
            new LeadTask { LeadId = lead.Id, Title = "done", DueAt = now.AddHours(-3), ReminderMinutesBefore = 0, AssignedToUserId = "u1", Status = LeadTaskStatus.Done });
        await h.Db.SaveChangesAsync();

        Assert.Equal(1, await h.Tasks.ProcessRemindersAsync(now));
        Assert.Equal(0, await h.Tasks.ProcessRemindersAsync(now));
        var reminder = Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.TaskReminder));
        Assert.Equal(new[] { "u1" }, reminder.To);

        Assert.Equal(1, await h.Tasks.ProcessOverdueAsync(now));
        Assert.Equal(0, await h.Tasks.ProcessOverdueAsync(now));
        var overdue = Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.TaskOverdue));
        Assert.Equal(new[] { "u2" }, overdue.To);
    }

    [Fact]
    public async Task Sla_is_off_by_default_then_notifies_and_escalates_once()
    {
        using var h = await StartAsync();
        var now = DateTime.UtcNow;
        var late = await h.AddLeadAsync("u1", l => l.SlaDueAt = now.AddMinutes(-30));
        var answered = await h.AddLeadAsync("u1", l => { l.SlaDueAt = now.AddMinutes(-30); l.FirstResponseAt = now.AddMinutes(-40); });
        var closed = await h.AddLeadAsync("u1", l => { l.SlaDueAt = now.AddMinutes(-30); l.IsClosed = true; });

        Assert.Null(await h.Sla.ComputeSlaDueAsync(now));
        Assert.Equal(0, await h.Sla.ProcessSlaAsync(now));
        Assert.Empty(h.Notes.Calls);

        var s = await h.Settings.GetAsync();
        s.SlaMinutes = 15;
        s.SlaEscalationMinutes = 10;
        s.EscalationUserId = "boss";
        await h.Settings.SaveAsync(s, "admin");

        Assert.Equal(now.AddMinutes(15), await h.Sla.ComputeSlaDueAsync(now));
        Assert.Equal(2, await h.Sla.ProcessSlaAsync(now)); // breach + escalation (30 minutes late, escalation after 10)
        Assert.Equal(0, await h.Sla.ProcessSlaAsync(now));

        Assert.All(h.Notes.Calls, c => Assert.Equal(late.Id, c.LeadId));
        Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.SlaBreach));
        var escalation = Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.SlaEscalation));
        Assert.Equal(new[] { "boss" }, escalation.To);

        var types = await h.Db.LeadActivities.AsNoTracking().Where(a => a.LeadId == late.Id).Select(a => a.Type).ToListAsync();
        Assert.Contains(LeadActivityType.SlaBreached, types);
        Assert.Contains(LeadActivityType.Escalated, types);
        Assert.False(await h.Db.LeadActivities.AnyAsync(a => a.LeadId == answered.Id || a.LeadId == closed.Id));
    }

    [Fact]
    public async Task Stale_alerts_are_off_by_default_fire_once_and_re_arm_when_activity_resumes()
    {
        using var h = await StartAsync();
        var t0 = DateTime.UtcNow;
        var lead = await h.AddLeadAsync("u1", l => l.LastActivityAt = t0.AddDays(-5));

        Assert.Equal(0, await h.Sla.ProcessStaleAsync(t0));

        var s = await h.Settings.GetAsync();
        s.StaleDays = 3;
        await h.Settings.SaveAsync(s, "admin");

        Assert.Equal(1, await h.Sla.ProcessStaleAsync(t0));
        Assert.Equal(0, await h.Sla.ProcessStaleAsync(t0));
        Assert.Single(h.Notes.Calls.Where(c => c.Kind == LeadNotificationKind.StaleLead && c.LeadId == lead.Id));

        // the alert itself does not count as activity
        Assert.True((await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id)).LastActivityAt <= t0.AddDays(-5).AddSeconds(1));

        // activity resumes, then a new quiet period alerts again
        var tracked = await h.Db.Leads.FirstAsync(l => l.Id == lead.Id);
        tracked.LastActivityAt = t0.AddHours(1);
        await h.Db.SaveChangesAsync();
        Assert.Equal(0, await h.Sla.ProcessStaleAsync(t0.AddHours(2)));
        Assert.Null((await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id)).StaleNotifiedAt);
        Assert.Equal(1, await h.Sla.ProcessStaleAsync(t0.AddDays(10)));
    }
}
