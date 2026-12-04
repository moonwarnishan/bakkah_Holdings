using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Pipeline;

/// <summary>
/// LM2: stage moves, reopen, tags, temperature, bulk actions, the Kanban board and saved views.
/// Every lead is loaded through LeadScopeFilter (out of scope = not found). IsClosed / ClosedAt / StageEnteredAt are
/// maintained here in the SAME save as the stage change, because IsClosed backs the open-lead unique indexes.
/// Collaborators of other modules are resolved lazily so module registration order and dependency cycles never matter.
/// </summary>
public sealed class LeadPipelineService : ILeadPipelineService
{
    public const int MaxBulk = 500;

    private readonly ApplicationDbContext _db;
    private readonly ILeadActivityService _activity;
    private readonly ILeadSettingsService _settings;
    private readonly IAuditLogService _audit;
    private readonly IServiceProvider _sp;

    public LeadPipelineService(ApplicationDbContext db, ILeadActivityService activity, ILeadSettingsService settings,
        IAuditLogService audit, IServiceProvider sp)
    {
        _db = db;
        _activity = activity;
        _settings = settings;
        _audit = audit;
        _sp = sp;
    }

    private ILeadScoringService Scoring => _sp.GetRequiredService<ILeadScoringService>();
    private ILeadNotificationService Notifications => _sp.GetRequiredService<ILeadNotificationService>();
    private ILeadAssignmentService Assignment => _sp.GetRequiredService<ILeadAssignmentService>();
    private ILeadService Leads => _sp.GetRequiredService<ILeadService>();

    private Task<Lead?> LoadScopedAsync(int leadId, LeadScope scope, CancellationToken ct) =>
        LeadScopeFilter.Apply(_db.Leads, scope).Where(l => l.MergedIntoLeadId == null).FirstOrDefaultAsync(l => l.Id == leadId, ct);

    // ----------------------------------------------------------------------------------------------- stage moves
    public async Task<LeadResult> MoveToStageAsync(int leadId, int stageId, int? lostReasonId, string? note, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LoadScopedAsync(leadId, scope, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");
        var stage = await _db.LeadStages.FirstOrDefaultAsync(s => s.Id == stageId && s.IsActive, ct);
        if (stage == null) return LeadResult.Fail("leads.err.stageNotFound");
        return await ApplyMoveAsync(lead, stage, lostReasonId, note, actorUserId, LeadActivityType.StageChanged, ct);
    }

    public async Task<LeadResult> ReopenAsync(int leadId, int? stageId, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LoadScopedAsync(leadId, scope, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");
        if (!lead.IsClosed) return LeadResult.Fail("leads.pipeline.err.notClosed");

        LeadStage? stage;
        if (stageId.HasValue) stage = await _db.LeadStages.FirstOrDefaultAsync(s => s.Id == stageId.Value && s.IsActive && s.Type == LeadStageType.Open, ct);
        else stage = await _db.LeadStages.Where(s => s.IsActive && s.Type == LeadStageType.Open && s.IsDefault).FirstOrDefaultAsync(ct)
                     ?? await _db.LeadStages.Where(s => s.IsActive && s.Type == LeadStageType.Open).OrderBy(s => s.SortOrder).FirstOrDefaultAsync(ct);
        if (stage == null) return LeadResult.Fail("leads.err.stageNotFound");
        return await ApplyMoveAsync(lead, stage, null, null, actorUserId, LeadActivityType.Reopened, ct);
    }

    private async Task<LeadResult> ApplyMoveAsync(Lead lead, LeadStage target, int? lostReasonId, string? note, string actorUserId, LeadActivityType activityType, CancellationToken ct)
    {
        var noteText = string.IsNullOrWhiteSpace(note) ? null : Cut(note.Trim(), 1000);

        LeadLostReason? reason = null;
        if (target.Type == LeadStageType.Lost)
        {
            if (!lostReasonId.HasValue) return LeadResult.Fail("leads.err.lostReasonRequired");
            reason = await _db.LeadLostReasons.FirstOrDefaultAsync(r => r.Id == lostReasonId.Value && r.IsActive, ct);
            if (reason == null) return LeadResult.Fail("leads.err.lostReasonRequired");
        }

        var fromStageId = lead.StageId;
        if (fromStageId == target.Id && activityType == LeadActivityType.StageChanged) return LeadResult.Ok(lead.Id);

        var reopening = lead.IsClosed && target.Type == LeadStageType.Open;
        if (reopening)
        {
            // Another open lead may have taken this phone / email while the lead was closed (unique open-lead keys).
            var conflictId = await FindOpenContactConflictAsync(lead, ct);
            if (conflictId.HasValue) return LeadResult.Fail("leads.err.duplicateContact", conflictId);
        }

        var now = DateTime.UtcNow;
        var wasClosed = lead.IsClosed;
        lead.StageId = target.Id;
        lead.Stage = target;
        lead.StageEnteredAt = now;
        lead.UpdatedAt = now;
        lead.IsClosed = target.Type != LeadStageType.Open;
        if (target.Type == LeadStageType.Open)
        {
            lead.ClosedAt = null;
            lead.LostReasonId = null;
            lead.LostNote = null;
        }
        else
        {
            if (!wasClosed || fromStageId != target.Id) lead.ClosedAt = now;
            if (target.Type == LeadStageType.Lost)
            {
                lead.LostReasonId = reason!.Id;
                lead.LostNote = noteText;
            }
            else
            {
                lead.LostReasonId = null;
                lead.LostNote = null;
            }
        }

        // A closed lead (Won / Lost / converted) has nothing left to follow up: open tasks are cancelled so they leave my-day and the overdue counters.
        if (target.Type != LeadStageType.Open)
        {
            foreach (var openTask in await _db.LeadTasks.Where(t => t.LeadId == lead.Id && t.Status == LeadTaskStatus.Open).ToListAsync(ct))
                openTask.Status = LeadTaskStatus.Cancelled;
            lead.NextFollowUpAt = null;
        }

        string? data = reason == null ? null : JsonSerializer.Serialize(new { lostReasonId = reason.Id });
        await _activity.AddAsync(new LeadActivityRequest
        {
            LeadId = lead.Id,
            Type = activityType,
            Body = noteText,
            DataJson = data,
            FromStageId = fromStageId,
            ToStageId = target.Id,
            ActorUserId = actorUserId
        }, saveChanges: false, ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();
            return LeadResult.Fail("leads.err.saveConflict");
        }
        catch (DbUpdateException) when (reopening)
        {
            _db.ChangeTracker.Clear();
            return LeadResult.Fail("leads.err.duplicateContact");
        }

        await _audit.LogAsync("LeadStageChanged", nameof(Lead), lead.Id.ToString(), "Lead moved to stage " + target.Code,
            new { from = fromStageId, to = target.Id, lostReasonId = reason?.Id });

        // Scoring and notification are best effort: the move itself is already committed.
        try { await Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.StageChanged, ct); } catch (Exception) when (!ct.IsCancellationRequested) { }
        if (target.Type == LeadStageType.Won)
        {
            try { await Notifications.NotifyAsync(LeadNotificationKind.LeadWon, lead.Id, null, null, ct); } catch (Exception) when (!ct.IsCancellationRequested) { }
        }
        return LeadResult.Ok(lead.Id);
    }

    private async Task<int?> FindOpenContactConflictAsync(Lead lead, CancellationToken ct)
    {
        var phone = lead.NormalizedPhone;
        var email = lead.NormalizedEmail;
        if (phone == null && email == null) return null;
        // One definition of "same person": primary keys, alternate phone and the keys of merged secondaries.
        var duplicates = _sp.GetRequiredService<BakkahHolding.Infrastructure.Services.Leads.Capture.LeadDuplicateService>();
        var matches = await duplicates.FindOpenMatchesAsync(phone, email, lead.Id, ct);
        if (matches.Count == 0)
        {
            var alt = LeadNormalizer.NormalizePhone(lead.AlternatePhone);
            if (alt != null) matches = await duplicates.FindOpenMatchesAsync(alt, null, lead.Id, ct);
        }
        return matches.Count > 0 ? matches[0].Id : null;
    }

    // ----------------------------------------------------------------------------------------------- tags / temperature
    public async Task<LeadResult> SetTagsAsync(int leadId, IReadOnlyCollection<int> tagIds, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LoadScopedAsync(leadId, scope, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");
        var wanted = (tagIds ?? Array.Empty<int>()).Distinct().ToList();
        var valid = await _db.LeadTags.Where(t => wanted.Contains(t.Id)).ToListAsync(ct);
        var maps = await _db.LeadTagMaps.Where(m => m.LeadId == leadId).ToListAsync(ct);
        var currentIds = maps.Select(m => m.TagId).ToHashSet();
        var newIds = valid.Where(t => t.IsActive).Select(t => t.Id).ToHashSet();
        // A tag that is inactive but already on the lead stays unless the user removed it from the form.
        foreach (var m in maps)
            if (!newIds.Contains(m.TagId) && valid.Any(t => t.Id == m.TagId && !t.IsActive)) newIds.Add(m.TagId);

        var toAdd = newIds.Except(currentIds).ToList();
        var toRemove = currentIds.Except(newIds).ToList();
        if (toAdd.Count == 0 && toRemove.Count == 0) return LeadResult.Ok(leadId);

        var names = await _db.LeadTags.Where(t => toAdd.Contains(t.Id) || toRemove.Contains(t.Id))
            .Select(t => new { t.Id, t.NameEn }).ToDictionaryAsync(t => t.Id, t => t.NameEn, ct);
        foreach (var id in toAdd)
            _db.LeadTagMaps.Add(new LeadTagMap { LeadId = leadId, TagId = id, CreatedByUserId = actorUserId });
        _db.LeadTagMaps.RemoveRange(maps.Where(m => toRemove.Contains(m.TagId)));

        var body = string.Join(", ", toAdd.Select(i => "+" + names.GetValueOrDefault(i, ""))
            .Concat(toRemove.Select(i => "-" + names.GetValueOrDefault(i, ""))));
        await _activity.AddAsync(new LeadActivityRequest { LeadId = leadId, Type = LeadActivityType.TagChanged, Body = Cut(body, 1000), ActorUserId = actorUserId }, saveChanges: false, ct);
        await _db.SaveChangesAsync(ct);
        return LeadResult.Ok(leadId);
    }

    public async Task<LeadResult> SetTemperatureAsync(int leadId, LeadTemperature temperature, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(temperature)) return LeadResult.Fail("leads.err.notFound");
        // The scoring service owns score / temperature (a manual temperature is a manual override there).
        return await Scoring.SetManualAsync(leadId, null, temperature, false, scope, actorUserId, ct);
    }

    // ----------------------------------------------------------------------------------------------- bulk
    public async Task<LeadBulkResult> BulkAsync(LeadBulkRequest request, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var ids = (request.LeadIds ?? Array.Empty<int>()).Where(i => i > 0).Distinct().Take(MaxBulk).ToList();
        var errors = new List<string>();
        var ok = 0;
        var skipped = 0;

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            _db.ChangeTracker.Clear(); // each lead is its own unit of work
            LeadResult result;
            try
            {
                result = request.Action switch
                {
                    LeadBulkAction.Assign => await Assignment.AssignAsync(id, string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId, null, null, scope, actorUserId, ct),
                    LeadBulkAction.ChangeStage => request.StageId.HasValue
                        ? await MoveToStageAsync(id, request.StageId.Value, request.LostReasonId, null, scope, actorUserId, ct)
                        : LeadResult.Fail("leads.err.stageNotFound"),
                    LeadBulkAction.AddTag or LeadBulkAction.RemoveTag => request.TagId.HasValue
                        ? await BulkTagAsync(id, request.TagId.Value, request.Action == LeadBulkAction.AddTag, scope, actorUserId, ct)
                        : LeadResult.Fail("leads.pipeline.err.tagNotFound"),
                    LeadBulkAction.Delete => await Leads.DeleteAsync(id, scope, actorUserId, ct),
                    LeadBulkAction.SetTemperature => request.Temperature.HasValue
                        ? await SetTemperatureAsync(id, request.Temperature.Value, scope, actorUserId, ct)
                        : LeadResult.Fail("leads.err.notFound"),
                    _ => LeadResult.Fail("leads.err.notFound")
                };
            }
            catch (DbUpdateException)
            {
                result = LeadResult.Fail("leads.err.saveConflict");
            }

            if (result.Success) ok++;
            else
            {
                skipped++;
                if (result.ErrorKey != null && !errors.Contains(result.ErrorKey)) errors.Add(result.ErrorKey);
            }
        }
        if (request.LeadIds != null && request.LeadIds.Count > ids.Count) skipped += request.LeadIds.Count - ids.Count;

        await _audit.LogAsync("LeadBulk", nameof(Lead), null, "Bulk lead action " + request.Action,
            new { action = request.Action.ToString(), requested = request.LeadIds?.Count ?? 0, succeeded = ok, skipped });
        return new LeadBulkResult(ok, skipped, errors);
    }

    private async Task<LeadResult> BulkTagAsync(int leadId, int tagId, bool add, LeadScope scope, string actorUserId, CancellationToken ct)
    {
        var lead = await LoadScopedAsync(leadId, scope, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");
        var tag = await _db.LeadTags.FirstOrDefaultAsync(t => t.Id == tagId, ct);
        if (tag == null || (add && !tag.IsActive)) return LeadResult.Fail("leads.pipeline.err.tagNotFound");
        var existing = await _db.LeadTagMaps.FirstOrDefaultAsync(m => m.LeadId == leadId && m.TagId == tagId, ct);
        if (add == (existing != null)) return LeadResult.Ok(leadId);
        if (add) _db.LeadTagMaps.Add(new LeadTagMap { LeadId = leadId, TagId = tagId, CreatedByUserId = actorUserId });
        else _db.LeadTagMaps.Remove(existing!);
        await _activity.AddAsync(new LeadActivityRequest
        {
            LeadId = leadId, Type = LeadActivityType.TagChanged, Body = (add ? "+" : "-") + tag.NameEn, ActorUserId = actorUserId
        }, saveChanges: false, ct);
        await _db.SaveChangesAsync(ct);
        return LeadResult.Ok(leadId);
    }

    // ----------------------------------------------------------------------------------------------- board
    public async Task<LeadBoard> GetBoardAsync(LeadSearchQuery filter, LeadScope scope, int perColumn = 30, CancellationToken ct = default)
    {
        perColumn = Math.Clamp(perColumn, 5, 100);
        var settings = await _settings.GetAsync(ct);
        var now = DateTime.UtcNow;
        var stages = await _db.LeadStages.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

        // The board decides the columns itself: stage filters of the list do not apply.
        var f = LeadSavedViewJson.TryParse(LeadSavedViewJson.Serialize(filter)) ?? new LeadSearchQuery();
        f.StageIds = null;
        f.StageType = null;
        var baseQuery = LeadQueryHelper.ApplyFilter(_db.Leads.AsNoTracking(), f, scope, settings.StaleDays, now);

        var columns = new List<LeadBoardColumn>();
        foreach (var stage in stages)
        {
            var stageId = stage.Id;
            var q = baseQuery.Where(l => l.StageId == stageId);
            var total = await q.CountAsync(ct);
            var items = total == 0
                ? new List<LeadListItem>()
                : await LeadQueryHelper.ProjectAsync(_db, q.OrderByDescending(l => l.LastActivityAt).ThenByDescending(l => l.Id), 0, perColumn, ct);
            columns.Add(new LeadBoardColumn(stage, items, total));
        }
        return new LeadBoard(columns);
    }

    /// <summary>More cards of one stage (Kanban "load more"): same filter and scope as the board.</summary>
    public async Task<(IReadOnlyList<LeadListItem> Items, int Total)> GetColumnAsync(int stageId, LeadSearchQuery filter, LeadScope scope, int skip, int take, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 100);
        skip = Math.Max(0, skip);
        var settings = await _settings.GetAsync(ct);
        var f = LeadSavedViewJson.TryParse(LeadSavedViewJson.Serialize(filter)) ?? new LeadSearchQuery();
        f.StageIds = null;
        f.StageType = null;
        var q = LeadQueryHelper.ApplyFilter(_db.Leads.AsNoTracking(), f, scope, settings.StaleDays, DateTime.UtcNow).Where(l => l.StageId == stageId);
        var total = await q.CountAsync(ct);
        var items = await LeadQueryHelper.ProjectAsync(_db, q.OrderByDescending(l => l.LastActivityAt).ThenByDescending(l => l.Id), skip, take, ct);
        return (items, total);
    }

    // ----------------------------------------------------------------------------------------------- saved views
    public async Task<IReadOnlyList<LeadSavedView>> GetSavedViewsAsync(string userId, CancellationToken ct = default) =>
        await _db.LeadSavedViews.AsNoTracking()
            .Where(v => v.UserId == userId || v.IsShared)
            .OrderBy(v => v.Name).ToListAsync(ct);

    public async Task<LeadResult> SaveViewAsync(LeadSavedView view, string userId, CancellationToken ct = default)
    {
        var name = (view.Name ?? string.Empty).Trim();
        if (name.Length == 0) return LeadResult.Fail("leads.pipeline.err.nameRequired");
        if (name.Length > 100) name = name[..100];
        var parsed = LeadSavedViewJson.TryParse(view.FilterJson);
        if (parsed == null) return LeadResult.Fail("leads.pipeline.err.invalidFilter");
        var json = LeadSavedViewJson.Serialize(parsed);

        LeadSavedView entity;
        if (view.Id == 0)
        {
            if (await _db.LeadSavedViews.CountAsync(v => v.UserId == userId, ct) >= 50) return LeadResult.Fail("leads.pipeline.err.tooManyViews");
            entity = new LeadSavedView { UserId = userId };
            _db.LeadSavedViews.Add(entity);
        }
        else
        {
            entity = await _db.LeadSavedViews.FirstOrDefaultAsync(v => v.Id == view.Id && v.UserId == userId, ct) ?? null!;
            if (entity == null) return LeadResult.Fail("leads.pipeline.err.viewNotFound");
            entity.UpdatedAt = DateTime.UtcNow;
        }
        entity.Name = name;
        entity.FilterJson = json;
        entity.IsShared = view.IsShared;
        await _db.SaveChangesAsync(ct);
        return LeadResult.Ok(entity.Id);
    }

    public async Task<LeadResult> DeleteViewAsync(int viewId, string userId, CancellationToken ct = default)
    {
        var entity = await _db.LeadSavedViews.FirstOrDefaultAsync(v => v.Id == viewId && v.UserId == userId, ct);
        if (entity == null) return LeadResult.Fail("leads.pipeline.err.viewNotFound");
        entity.IsDeleted = true;
        entity.DeletedAt = DateTime.UtcNow;
        entity.DeletedBy = userId;
        await _db.SaveChangesAsync(ct);
        return LeadResult.Ok(viewId);
    }

    private static string Cut(string value, int max) => value.Length > max ? value[..max] : value;
}
