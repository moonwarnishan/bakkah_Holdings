using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// LM3: follow-up tasks of a lead, the "my day" view and the reminder / overdue jobs.
/// Visibility: a task is visible ONLY when its lead is inside the viewer's LeadScope (an assignment alone never exposes a lead,
/// so a task of a reassigned lead disappears for the old assignee). Out of scope = not found (no IDOR).
/// </summary>
public sealed class LeadTaskService : ILeadTaskService
{
    private const int BatchSize = 200;
    private const int MaxBatchesPerRun = 5;
    private const int MaxReminderMinutes = 60 * 24 * 30;
    private const int UpcomingDays = 7;
    private const int MyDayListCap = 100;
    private static readonly TimeSpan ReminderGrace = TimeSpan.FromDays(1);

    private readonly ApplicationDbContext _db;
    private readonly ILeadActivityService _activities;
    private readonly ILeadVisibility _visibility;
    private readonly IPermissionService _permissions;
    private readonly ILeadNotificationService _notifications;
    private readonly ILeadSettingsService _settings;
    private readonly ILogger<LeadTaskService> _log;

    public LeadTaskService(
        ApplicationDbContext db, ILeadActivityService activities, ILeadVisibility visibility, IPermissionService permissions,
        ILeadNotificationService notifications, ILeadSettingsService settings, ILogger<LeadTaskService> log)
    {
        _db = db;
        _activities = activities;
        _visibility = visibility;
        _permissions = permissions;
        _notifications = notifications;
        _settings = settings;
        _log = log;
    }

    // ------------------------------------------------------------------------------------------ commands

    public async Task<LeadResult> CreateAsync(LeadTaskInput input, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var invalid = Validate(input);
        if (invalid != null) return LeadResult.Fail(invalid);

        var lead = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .FirstOrDefaultAsync(l => l.Id == input.LeadId && l.AnonymizedAt == null, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");

        var assignee = string.IsNullOrWhiteSpace(input.AssignedToUserId) ? actorUserId : input.AssignedToUserId.Trim();
        var assigneeError = await AssigneeErrorAsync(assignee, actorUserId, lead, ct);
        if (assigneeError != null) return LeadResult.Fail(assigneeError);

        var task = new LeadTask
        {
            LeadId = lead.Id,
            Title = Clean(input.Title, 300)!,
            Description = Clean(input.Description, 2000),
            Type = input.Type,
            Priority = input.Priority,
            Status = LeadTaskStatus.Open,
            DueAt = input.DueAtUtc,
            ReminderMinutesBefore = input.ReminderMinutesBefore,
            AssignedToUserId = assignee,
            CreatedByUserId = actorUserId,
            CreatedAt = DateTime.UtcNow,
            // Already due: only the overdue alert applies, never a "due soon" reminder on top of it.
            ReminderSentAt = input.DueAtUtc <= DateTime.UtcNow ? DateTime.UtcNow : null
        };
        _db.LeadTasks.Add(task);
        await _db.SaveChangesAsync(ct);

        await LogAsync(lead.Id, LeadActivityType.TaskCreated, task, actorUserId, null, ct);
        await RecomputeNextFollowUpAsync(lead.Id, ct);
        return LeadResult.Ok(lead.Id);
    }

    public async Task<LeadResult> UpdateAsync(int taskId, LeadTaskInput input, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var invalid = Validate(input);
        if (invalid != null) return LeadResult.Fail(invalid);

        var task = await LoadVisibleAsync(taskId, scope, ct);
        if (task == null) return LeadResult.Fail("leads.err.taskNotFound");
        if (task.Status != LeadTaskStatus.Open) return LeadResult.Fail("leads.tasks.err.notOpen");

        var assignee = string.IsNullOrWhiteSpace(input.AssignedToUserId) ? task.AssignedToUserId : input.AssignedToUserId.Trim();
        if (!string.Equals(assignee, task.AssignedToUserId, StringComparison.Ordinal))
        {
            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == task.LeadId, ct);
            if (lead == null) return LeadResult.Fail("leads.err.notFound");
            var assigneeError = await AssigneeErrorAsync(assignee, actorUserId, lead, ct);
            if (assigneeError != null) return LeadResult.Fail(assigneeError);
        }

        var timingChanged = task.DueAt != input.DueAtUtc || task.ReminderMinutesBefore != input.ReminderMinutesBefore
            || !string.Equals(assignee, task.AssignedToUserId, StringComparison.Ordinal);

        task.Title = Clean(input.Title, 300)!;
        task.Description = Clean(input.Description, 2000);
        task.Type = input.Type;
        task.Priority = input.Priority;
        task.DueAt = input.DueAtUtc;
        task.ReminderMinutesBefore = input.ReminderMinutesBefore;
        task.AssignedToUserId = assignee;
        task.UpdatedAt = DateTime.UtcNow;
        if (timingChanged)
        {
            // A moved task reminds (and, when late, alerts) again.
            task.ReminderSentAt = task.DueAt <= DateTime.UtcNow ? DateTime.UtcNow : null;
            task.OverdueNotifiedAt = null;
        }
        await _db.SaveChangesAsync(ct);

        await RecomputeNextFollowUpAsync(task.LeadId, ct);
        return LeadResult.Ok(task.LeadId);
    }

    public async Task<LeadResult> CompleteAsync(int taskId, string? outcomeNote, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var task = await LoadVisibleAsync(taskId, scope, ct);
        if (task == null) return LeadResult.Fail("leads.err.taskNotFound");
        if (task.Status == LeadTaskStatus.Done) return LeadResult.Ok(task.LeadId); // idempotent
        if (task.Status != LeadTaskStatus.Open) return LeadResult.Fail("leads.tasks.err.notOpen");

        var now = DateTime.UtcNow;
        task.Status = LeadTaskStatus.Done;
        task.CompletedAt = now;
        task.CompletedByUserId = actorUserId;
        task.OutcomeNote = Clean(outcomeNote, 1000);
        task.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);

        await LogAsync(task.LeadId, LeadActivityType.TaskCompleted, task, actorUserId, task.OutcomeNote, ct);
        await RecomputeNextFollowUpAsync(task.LeadId, ct);
        return LeadResult.Ok(task.LeadId);
    }

    public async Task<LeadResult> ReopenAsync(int taskId, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var task = await LoadVisibleAsync(taskId, scope, ct);
        if (task == null) return LeadResult.Fail("leads.err.taskNotFound");
        if (task.Status == LeadTaskStatus.Open) return LeadResult.Ok(task.LeadId); // idempotent

        var now = DateTime.UtcNow;
        task.Status = LeadTaskStatus.Open;
        task.CompletedAt = null;
        task.CompletedByUserId = null;
        task.OutcomeNote = null;
        task.UpdatedAt = now;
        // A reopened task that is already late is not reminded for a time in the past, but is flagged overdue once.
        task.ReminderSentAt = task.DueAt <= now ? now : null;
        task.OverdueNotifiedAt = null;
        await _db.SaveChangesAsync(ct);

        await RecomputeNextFollowUpAsync(task.LeadId, ct);
        return LeadResult.Ok(task.LeadId);
    }

    public async Task<LeadResult> CancelAsync(int taskId, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var task = await LoadVisibleAsync(taskId, scope, ct);
        if (task == null) return LeadResult.Fail("leads.err.taskNotFound");
        if (task.Status == LeadTaskStatus.Cancelled) return LeadResult.Ok(task.LeadId);
        if (task.Status != LeadTaskStatus.Open) return LeadResult.Fail("leads.tasks.err.notOpen");

        task.Status = LeadTaskStatus.Cancelled;
        task.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await RecomputeNextFollowUpAsync(task.LeadId, ct);
        return LeadResult.Ok(task.LeadId);
    }

    public async Task<LeadResult> DeleteAsync(int taskId, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var task = await LoadVisibleAsync(taskId, scope, ct);
        if (task == null) return LeadResult.Fail("leads.err.taskNotFound");

        task.IsDeleted = true;
        task.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await RecomputeNextFollowUpAsync(task.LeadId, ct);
        return LeadResult.Ok(task.LeadId);
    }

    // ------------------------------------------------------------------------------------------ queries

    public async Task<LeadTask?> GetAsync(int taskId, LeadScope scope, CancellationToken ct = default) =>
        await Visible(scope).AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId, ct);

    public async Task<IReadOnlyList<LeadTaskItem>> ListForLeadAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        // The lead itself must be inside the scope (an assigned task alone does not open the whole lead timeline).
        var visible = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).AnyAsync(l => l.Id == leadId, ct);
        if (!visible) return Array.Empty<LeadTaskItem>();

        var tasks = await _db.LeadTasks.AsNoTracking().Where(t => t.LeadId == leadId)
            .OrderBy(t => t.Status).ThenBy(t => t.Status == LeadTaskStatus.Open ? t.DueAt : DateTime.MaxValue)
            .ThenByDescending(t => t.CompletedAt)
            .Take(100).ToListAsync(ct);
        return await ToItemsAsync(tasks, DateTime.UtcNow, ct);
    }

    public async Task<PagedList<LeadTaskItem>> SearchAsync(LeadTaskQuery query, LeadScope scope, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Max(1, query.Page);

        var q = Visible(scope).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.AssignedToUserId)) { var a = query.AssignedToUserId; q = q.Where(t => t.AssignedToUserId == a); }
        if (query.LeadId.HasValue) { var lid = query.LeadId.Value; q = q.Where(t => t.LeadId == lid); }
        if (query.Status.HasValue) { var st = query.Status.Value; q = q.Where(t => t.Status == st); }
        if (query.Overdue == true) q = q.Where(t => t.Status == LeadTaskStatus.Open && t.DueAt < now);
        else if (query.Overdue == false) q = q.Where(t => !(t.Status == LeadTaskStatus.Open && t.DueAt < now));
        if (query.DueFromUtc.HasValue) { var f = query.DueFromUtc.Value; q = q.Where(t => t.DueAt >= f); }
        if (query.DueToUtc.HasValue) { var to = query.DueToUtc.Value; q = q.Where(t => t.DueAt < to); }

        var total = await q.CountAsync(ct);
        var tasks = await q.OrderBy(t => t.Status).ThenBy(t => t.DueAt).ThenBy(t => t.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedList<LeadTaskItem>(await ToItemsAsync(tasks, now, ct), page, pageSize, total);
    }

    public async Task<LeadMyDay> GetMyDayAsync(string userId, LeadScope scope, CancellationToken ct = default)
    {
        var empty = new LeadMyDay(Array.Empty<LeadTaskItem>(), Array.Empty<LeadTaskItem>(), Array.Empty<LeadTaskItem>(), 0, 0);
        // "My day" is always about the signed-in user only.
        if (string.IsNullOrEmpty(userId) || !string.Equals(userId, scope.UserId, StringComparison.Ordinal) || scope.Level == LeadScopeLevel.None)
            return empty;

        var now = DateTime.UtcNow;
        var todayStart = BusinessTime.StartOfDayUtc(BusinessTime.LocalDate(now));
        var tomorrowStart = todayStart.AddDays(1);
        var upcomingEnd = todayStart.AddDays(1 + UpcomingDays);

        var mine = Visible(scope).AsNoTracking().Where(t => t.AssignedToUserId == userId && t.Status == LeadTaskStatus.Open);

        var overdue = await mine.Where(t => t.DueAt < now).OrderBy(t => t.DueAt).Take(MyDayListCap).ToListAsync(ct);
        var today = await mine.Where(t => t.DueAt >= now && t.DueAt < tomorrowStart).OrderBy(t => t.DueAt).Take(MyDayListCap).ToListAsync(ct);
        var upcoming = await mine.Where(t => t.DueAt >= tomorrowStart && t.DueAt < upcomingEnd).OrderBy(t => t.DueAt).Take(MyDayListCap).ToListAsync(ct);

        var openLeads = LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Where(l => !l.IsClosed && l.MergedIntoLeadId == null && l.AnonymizedAt == null);

        var uncontacted = await openLeads
            .Where(l => l.FirstResponseAt == null && (l.OwnerUserId == userId || l.OwnerUserId == null))
            .CountAsync(ct);

        var staleDays = (await _settings.GetAsync(ct)).StaleDays;
        var stale = 0;
        if (staleDays > 0)
        {
            var cutoff = now.AddDays(-staleDays);
            stale = await openLeads.Where(l => l.OwnerUserId == userId && l.LastActivityAt <= cutoff).CountAsync(ct);
        }

        return new LeadMyDay(
            await ToItemsAsync(overdue, now, ct), await ToItemsAsync(today, now, ct), await ToItemsAsync(upcoming, now, ct),
            uncontacted, stale);
    }

    public async Task RecomputeNextFollowUpAsync(int leadId, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var lead = await _db.Leads.FirstOrDefaultAsync(l => l.Id == leadId, ct);
            if (lead == null) return;

            var next = await _db.LeadTasks.Where(t => t.LeadId == leadId && t.Status == LeadTaskStatus.Open)
                .MinAsync(t => (DateTime?)t.DueAt, ct);
            if (lead.NextFollowUpAt == next) return;

            lead.NextFollowUpAt = next;
            try
            {
                await _db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException)
            {
                await _db.Entry(lead).ReloadAsync(ct); // lost the race (another writer touched the lead): recompute on fresh values
            }
        }
    }

    // ------------------------------------------------------------------------------------------ background jobs

    public async Task<int> ProcessRemindersAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var failed = new HashSet<int>(); // released this run: not retried within the same pass
        var acted = 0;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var skipIds = failed.ToList();
            var due = await _db.LeadTasks
                .Where(t => t.Status == LeadTaskStatus.Open && t.ReminderMinutesBefore != null && t.ReminderSentAt == null && !skipIds.Contains(t.Id)
                    && t.DueAt.AddMinutes(-t.ReminderMinutesBefore!.Value) <= nowUtc
                    && _db.Leads.Any(l => l.Id == t.LeadId && !l.IsClosed && l.MergedIntoLeadId == null && l.AnonymizedAt == null))
                .OrderBy(t => t.DueAt).Take(BatchSize).ToListAsync(ct);
            if (due.Count == 0) break;

            // Claim first (idempotent): a crash after this point loses at most one reminder, never repeats it.
            foreach (var t in due) t.ReminderSentAt = nowUtc;
            if (!await SaveClaimAsync(ct)) break;

            foreach (var t in due)
            {
                ct.ThrowIfCancellationRequested();
                // Reminding for something that was due more than a day ago is noise (the overdue alert covers it).
                if (nowUtc - t.DueAt > ReminderGrace) continue;
                if (await NotifyTaskAsync(LeadNotificationKind.TaskReminder, t, ct)) acted++;
                else { failed.Add(t.Id); await ReleaseClaimAsync(t.Id, x => x.ReminderSentAt = null, ct); }
            }
            if (due.Count < BatchSize) break;
        }
        return acted;
    }

    public async Task<int> ProcessOverdueAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var failed = new HashSet<int>();
        var acted = 0;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var skipIds = failed.ToList();
            var late = await _db.LeadTasks
                .Where(t => t.Status == LeadTaskStatus.Open && t.OverdueNotifiedAt == null && t.DueAt < nowUtc && !skipIds.Contains(t.Id)
                    && _db.Leads.Any(l => l.Id == t.LeadId && !l.IsClosed && l.MergedIntoLeadId == null && l.AnonymizedAt == null))
                .OrderBy(t => t.DueAt).Take(BatchSize).ToListAsync(ct);
            if (late.Count == 0) break;

            foreach (var t in late) t.OverdueNotifiedAt = nowUtc;
            if (!await SaveClaimAsync(ct)) break;

            foreach (var t in late)
            {
                ct.ThrowIfCancellationRequested();
                if (await NotifyTaskAsync(LeadNotificationKind.TaskOverdue, t, ct)) acted++;
                else { failed.Add(t.Id); await ReleaseClaimAsync(t.Id, x => x.OverdueNotifiedAt = null, ct); }
            }
            if (late.Count < BatchSize) break;
        }
        return acted;
    }

    // ------------------------------------------------------------------------------------------ helpers

    /// <summary>True when delivered (or nothing to deliver); false after a transient failure so the claim is released.</summary>
    private async Task<bool> NotifyTaskAsync(LeadNotificationKind kind, LeadTask task, CancellationToken ct)
    {
        try
        {
            return await _notifications.TryNotifyAsync(kind, task.LeadId, new[] { task.AssignedToUserId }, task.Title, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Task notification failed for task {TaskId}: {Type}", task.Id, ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Saves a batch claim. A failed save leaves no tracked leftovers (they would fail the next step of the same run too).</summary>
    private async Task<bool> SaveClaimAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            _log.LogWarning("Task job claim failed: {Type}", ex.GetType().Name);
            _db.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task ReleaseClaimAsync(int taskId, Action<LeadTask> unmark, CancellationToken ct)
    {
        try
        {
            var fresh = await _db.LeadTasks.FirstOrDefaultAsync(t => t.Id == taskId, ct);
            if (fresh == null) return;
            unmark(fresh);
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _log.LogWarning("Task job release failed: {Type}", ex.GetType().Name);
            _db.ChangeTracker.Clear();
        }
    }

    /// <summary>Tasks the viewer may see: live lead in scope, or assigned to the viewer (lead still live).</summary>
    private IQueryable<LeadTask> Visible(LeadScope scope)
    {
        if (scope.Level == LeadScopeLevel.None) return _db.LeadTasks.Where(t => false);

        var liveLeadIds = _db.Leads.Select(l => l.Id);
        if (scope.Level == LeadScopeLevel.All)
            return _db.LeadTasks.Where(t => liveLeadIds.Contains(t.LeadId));

        var scopedLeadIds = LeadScopeFilter.Apply(_db.Leads, scope).Select(l => l.Id);
        return _db.LeadTasks.Where(t => liveLeadIds.Contains(t.LeadId) && scopedLeadIds.Contains(t.LeadId));
    }

    private Task<LeadTask?> LoadVisibleAsync(int taskId, LeadScope scope, CancellationToken ct) =>
        Visible(scope).FirstOrDefaultAsync(t => t.Id == taskId, ct);

    private async Task<IReadOnlyList<LeadTaskItem>> ToItemsAsync(IReadOnlyList<LeadTask> tasks, DateTime now, CancellationToken ct)
    {
        if (tasks.Count == 0) return Array.Empty<LeadTaskItem>();

        var leadIds = tasks.Select(t => t.LeadId).Distinct().ToList();
        var leads = await _db.Leads.AsNoTracking().Where(l => leadIds.Contains(l.Id))
            .Select(l => new { l.Id, l.ReferenceNo, l.Name }).ToDictionaryAsync(l => l.Id, ct);

        var userIds = tasks.Select(t => t.AssignedToUserId).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email }).ToDictionaryAsync(u => u.Id, ct);

        var items = new List<LeadTaskItem>(tasks.Count);
        foreach (var t in tasks)
        {
            if (!leads.TryGetValue(t.LeadId, out var lead)) continue;
            string? assignee = null;
            if (users.TryGetValue(t.AssignedToUserId, out var u))
            {
                var name = (u.FirstName + " " + u.LastName).Trim();
                assignee = string.IsNullOrWhiteSpace(name) ? u.Email : name;
            }
            items.Add(new LeadTaskItem(
                t.Id, t.LeadId, lead.ReferenceNo, lead.Name, t.Title, t.Description, t.Type, t.Priority, t.Status, t.DueAt,
                t.Status == LeadTaskStatus.Open && t.DueAt < now, t.AssignedToUserId, assignee, t.CompletedAt));
        }
        return items;
    }

    /// <summary>The assignee must be an active user who may own leads (leads.view.own + leads.edit) and can open this lead.</summary>
    private async Task<string?> AssigneeErrorAsync(string assigneeId, string actorUserId, Lead lead, CancellationToken ct)
    {
        const string invalid = "leads.err.assigneeInvalid";
        var active = await _db.Users.AsNoTracking().AnyAsync(u => u.Id == assigneeId && u.IsActive, ct);
        if (!active) return invalid;
        if (string.Equals(assigneeId, actorUserId, StringComparison.Ordinal)) return null; // the actor already passed the scope check

        var perms = await _permissions.GetUserPermissionsAsync(assigneeId, ct);
        var canView = perms.Contains(Permissions.Leads.ViewOwn) || perms.Contains(Permissions.Leads.ViewTeam) || perms.Contains(Permissions.Leads.ViewAll);
        if (!canView || !perms.Contains(Permissions.Leads.Edit)) return invalid;

        var assigneeScope = await _visibility.GetScopeAsync(assigneeId, ct);
        return _visibility.CanAccess(lead, assigneeScope) ? null : "leads.err.assigneeNoAccess";
    }

    private static string? Validate(LeadTaskInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Title)) return "leads.tasks.err.titleRequired";
        if (!Enum.IsDefined(input.Type) || !Enum.IsDefined(input.Priority)) return "leads.tasks.err.invalid";
        var due = input.DueAtUtc;
        if (due.Year < 2000 || due > DateTime.UtcNow.AddYears(5)) return "leads.tasks.err.dueInvalid";
        if (input.ReminderMinutesBefore is < 0 or > MaxReminderMinutes) return "leads.tasks.err.invalid";
        return null;
    }

    /// <summary>Trim, strip control characters (keeping line breaks) and cap the length; null when empty.</summary>
    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var sb = new System.Text.StringBuilder(Math.Min(s.Length, max));
        foreach (var c in s.Trim())
        {
            if (sb.Length >= max) break;
            sb.Append(char.IsControl(c) && c != '\n' && c != '\r' ? ' ' : c);
        }
        return sb.ToString();
    }

    private async Task LogAsync(int leadId, LeadActivityType type, LeadTask task, string actorUserId, string? body, CancellationToken ct)
    {
        try
        {
            await _activities.AddAsync(new LeadActivityRequest
            {
                LeadId = leadId,
                Type = type,
                Title = task.Title,
                Body = body,
                ActorUserId = actorUserId,
                DataJson = JsonSerializer.Serialize(new { taskId = task.Id, dueAt = task.DueAt, taskType = task.Type.ToString() })
            }, true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The task itself is saved; a missing timeline row must not fail the request.
            _log.LogWarning("Timeline row for task {TaskId} failed: {Type}", task.Id, ex.GetType().Name);
        }
    }
}
