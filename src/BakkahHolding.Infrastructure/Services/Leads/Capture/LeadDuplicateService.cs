using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>
/// Duplicate detection and manual merge / unmerge (LM1). The automatic merge on submission lives in <see cref="LeadService"/>;
/// it uses <see cref="FindOpenMatchesAsync"/> and <see cref="FindClosedMatchAsync"/> from here so there is one definition of "same person".
/// </summary>
public sealed class LeadDuplicateService : ILeadDuplicateService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly ApplicationDbContext _db;
    private readonly ILeadSettingsService _settings;
    private readonly ILeadActivityService _activities;
    private readonly IAuditLogService _audit;
    private readonly ILogger<LeadDuplicateService> _log;

    public LeadDuplicateService(ApplicationDbContext db, ILeadSettingsService settings, ILeadActivityService activities,
        IAuditLogService audit, ILogger<LeadDuplicateService> log)
    {
        _db = db;
        _settings = settings;
        _activities = activities;
        _audit = audit;
        _log = log;
    }

    /// <summary>What a manual merge moved, stored as DataJson of the primary's Merged activity so Unmerge can undo exactly that.</summary>
    internal sealed class MergeMarker
    {
        public int MergedFromLeadId { get; set; }
        public List<long> ActivityIds { get; set; } = new();
        public List<int> TaskIds { get; set; } = new();
        public List<int> DocumentIds { get; set; } = new();
        public List<int> ConsentIds { get; set; } = new();
        public List<int> HistoryIds { get; set; } = new();
        public List<int> TagIds { get; set; } = new();
        public List<int> AddedPrimaryTagIds { get; set; } = new();
        public bool CopiedPhone { get; set; }
        public bool CopiedEmail { get; set; }
        public DateTime? SecondaryNextFollowUpAt { get; set; }
        public int DuplicateCountMoved { get; set; }
        /// <summary>Leads that had been merged into the secondary earlier; they were re-pointed to the primary (chain repair).</summary>
        public List<int> RepointedLeadIds { get; set; } = new();
        /// <summary>Primary field values before / after the merge, so unmerge can give back exactly what the merge changed.</summary>
        public FieldSnapshot? Before { get; set; }
        public FieldSnapshot? After { get; set; }
    }

    internal sealed class FieldSnapshot
    {
        public string? Name { get; set; }
        public string? AlternatePhone { get; set; }
        public LeadInterestType InterestType { get; set; }
        public int? PropertyId { get; set; }
        public int? ProjectId { get; set; }
        public int? ServiceItemId { get; set; }
        public decimal? BudgetMin { get; set; }
        public decimal? BudgetMax { get; set; }
        public string? PreferredArea { get; set; }
        public string? Message { get; set; }
        public decimal? ExpectedValue { get; set; }
        public string? UserId { get; set; }
        public DateTime? FirstResponseAt { get; set; }
        public DateTime? NextFollowUpAt { get; set; }
        public bool ConsentGiven { get; set; }
        public DateTime? ConsentAt { get; set; }

        public static FieldSnapshot From(Lead l) => new()
        {
            Name = l.Name, AlternatePhone = l.AlternatePhone, InterestType = l.InterestType, PropertyId = l.PropertyId,
            ProjectId = l.ProjectId, ServiceItemId = l.ServiceItemId, BudgetMin = l.BudgetMin, BudgetMax = l.BudgetMax,
            PreferredArea = l.PreferredArea, Message = l.Message, ExpectedValue = l.ExpectedValue, UserId = l.UserId,
            FirstResponseAt = l.FirstResponseAt, NextFollowUpAt = l.NextFollowUpAt, ConsentGiven = l.ConsentGiven, ConsentAt = l.ConsentAt
        };

        /// <summary>Puts back every field the merge changed, unless somebody edited it after the merge.</summary>
        public static void Restore(Lead l, FieldSnapshot before, FieldSnapshot after)
        {
            if (l.Name == after.Name) l.Name = before.Name ?? l.Name;
            if (l.AlternatePhone == after.AlternatePhone) l.AlternatePhone = before.AlternatePhone;
            if (l.InterestType == after.InterestType) l.InterestType = before.InterestType;
            if (l.PropertyId == after.PropertyId) l.PropertyId = before.PropertyId;
            if (l.ProjectId == after.ProjectId) l.ProjectId = before.ProjectId;
            if (l.ServiceItemId == after.ServiceItemId) l.ServiceItemId = before.ServiceItemId;
            if (l.BudgetMin == after.BudgetMin) l.BudgetMin = before.BudgetMin;
            if (l.BudgetMax == after.BudgetMax) l.BudgetMax = before.BudgetMax;
            if (l.PreferredArea == after.PreferredArea) l.PreferredArea = before.PreferredArea;
            if (l.Message == after.Message) l.Message = before.Message;
            if (l.ExpectedValue == after.ExpectedValue) l.ExpectedValue = before.ExpectedValue;
            if (l.UserId == after.UserId) l.UserId = before.UserId;
            if (l.FirstResponseAt == after.FirstResponseAt) l.FirstResponseAt = before.FirstResponseAt;
            if (l.NextFollowUpAt == after.NextFollowUpAt) l.NextFollowUpAt = before.NextFollowUpAt;
            if (l.ConsentGiven == after.ConsentGiven && l.ConsentAt == after.ConsentAt) { l.ConsentGiven = before.ConsentGiven; l.ConsentAt = before.ConsentAt; }
        }
    }

    // ------------------------------------------------------------------ matching

    /// <summary>Open (not closed, not merged, not anonymized, not deleted) leads matching the phone OR email key, oldest first. Tracked.</summary>
    public async Task<List<Lead>> FindOpenMatchesAsync(string? normalizedPhone, string? normalizedEmail, int? excludeLeadId, CancellationToken ct = default)
    {
        if (normalizedPhone == null && normalizedEmail == null) return new List<Lead>();
        var p = normalizedPhone;
        var e = normalizedEmail;
        var ap = p == null ? null : "+" + p; // canonical alternate phone learned from a merge
        // A manually merged secondary keeps its contact keys: a later submission with them joins the primary it was merged into.
        var viaMerged = _db.Leads.Where(s => s.MergedIntoLeadId != null && ((p != null && (s.NormalizedPhone == p || s.AlternatePhone == ap)) || (e != null && s.NormalizedEmail == e)))
            .Select(s => s.MergedIntoLeadId);
        var q = _db.Leads.Where(l => !l.IsClosed && l.MergedIntoLeadId == null && l.AnonymizedAt == null
            && ((p != null && (l.NormalizedPhone == p || l.AlternatePhone == ap)) || (e != null && l.NormalizedEmail == e) || viaMerged.Contains(l.Id)));
        if (excludeLeadId.HasValue)
        {
            var ex = excludeLeadId.Value;
            q = q.Where(l => l.Id != ex);
        }
        return await q.OrderBy(l => l.Id).ToListAsync(ct);
    }

    /// <summary>Newest closed lead for the keys, with the reopen window evaluated at <paramref name="atUtc"/>. Tracked.</summary>
    public async Task<LeadDuplicateMatch?> FindClosedMatchAsync(string? normalizedPhone, string? normalizedEmail, int? excludeLeadId,
        DateTime atUtc, int reopenWindowDays, CancellationToken ct = default)
    {
        if (normalizedPhone == null && normalizedEmail == null) return null;
        var p = normalizedPhone;
        var e = normalizedEmail;
        var ap = p == null ? null : "+" + p; // canonical alternate phone learned from a merge
        var viaMerged = _db.Leads.Where(s => s.MergedIntoLeadId != null && ((p != null && (s.NormalizedPhone == p || s.AlternatePhone == ap)) || (e != null && s.NormalizedEmail == e)))
            .Select(s => s.MergedIntoLeadId);
        var q = _db.Leads.Where(l => l.IsClosed && l.MergedIntoLeadId == null && l.AnonymizedAt == null
            && ((p != null && (l.NormalizedPhone == p || l.AlternatePhone == ap)) || (e != null && l.NormalizedEmail == e) || viaMerged.Contains(l.Id)));
        if (excludeLeadId.HasValue)
        {
            var ex = excludeLeadId.Value;
            q = q.Where(l => l.Id != ex);
        }
        var closed = await q.OrderByDescending(l => l.ClosedAt ?? l.CreatedAt).FirstOrDefaultAsync(ct);
        if (closed == null) return null;

        var closedAt = closed.ClosedAt ?? closed.CreatedAt;
        var inside = reopenWindowDays > 0 && closedAt >= atUtc.AddDays(-reopenWindowDays);
        return new LeadDuplicateMatch(closed, p != null && closed.NormalizedPhone == p, e != null && closed.NormalizedEmail == e, true, inside);
    }

    public async Task<LeadDuplicateMatch?> FindMatchAsync(string? normalizedPhone, string? normalizedEmail, int? excludeLeadId = null, CancellationToken ct = default)
    {
        var open = await FindOpenMatchesAsync(normalizedPhone, normalizedEmail, excludeLeadId, ct);
        if (open.Count > 0)
        {
            var l = open[0];
            return new LeadDuplicateMatch(l, normalizedPhone != null && l.NormalizedPhone == normalizedPhone,
                normalizedEmail != null && l.NormalizedEmail == normalizedEmail, false, true);
        }
        var settings = await _settings.GetAsync(ct);
        return await FindClosedMatchAsync(normalizedPhone, normalizedEmail, excludeLeadId, DateTime.UtcNow, settings.ReopenWindowDays, ct);
    }

    public async Task<IReadOnlyList<LeadDuplicateCandidate>> FindCandidatesAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return Array.Empty<LeadDuplicateCandidate>();
        var p = lead.NormalizedPhone;
        var e = lead.NormalizedEmail;
        if (p == null && e == null) return Array.Empty<LeadDuplicateCandidate>();

        // The candidates are scoped too: a person never learns that a lead they may not see exists.
        var rows = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Where(l => l.Id != leadId && l.MergedIntoLeadId == null && l.AnonymizedAt == null
                && ((p != null && l.NormalizedPhone == p) || (e != null && l.NormalizedEmail == e)))
            .OrderByDescending(l => l.Id).Take(20)
            .Select(l => new
            {
                l.Id, l.ReferenceNo, l.Name, l.Phone, l.Email, l.NormalizedPhone, l.NormalizedEmail, l.IsClosed,
                StageEn = l.Stage!.NameEn, StageBn = l.Stage.NameBn
            }).ToListAsync(ct);

        return rows.Select(r => new LeadDuplicateCandidate(r.Id, r.ReferenceNo, r.Name, r.Phone, r.Email,
            p != null && r.NormalizedPhone == p, e != null && r.NormalizedEmail == e, r.IsClosed, r.StageEn, r.StageBn)).ToList();
    }

    // ------------------------------------------------------------------ manual merge

    public async Task<LeadResult> MergeAsync(int primaryLeadId, int secondaryLeadId, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        if (primaryLeadId == secondaryLeadId) return LeadResult.Fail("leads.err.mergeSame");
        try
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(() => MergeCoreAsync(primaryLeadId, secondaryLeadId, scope, actorUserId, ct));
        }
        catch (DbUpdateException ex)
        {
            _db.ChangeTracker.Clear();
            _log.LogWarning("Lead merge failed: {Type}", ex.GetType().Name);
            return LeadResult.Fail("leads.err.saveConflict");
        }
    }

    private async Task<LeadResult> MergeCoreAsync(int primaryId, int secondaryId, LeadScope scope, string actor, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;

        var primary = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == primaryId, ct);
        var secondary = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == secondaryId, ct);
        if (primary == null || secondary == null) return LeadResult.Fail("leads.err.notFound");
        if (primary.MergedIntoLeadId != null || secondary.MergedIntoLeadId != null) return LeadResult.Fail("leads.capture.err.alreadyMerged");
        if (primary.AnonymizedAt != null || secondary.AnonymizedAt != null) return LeadResult.Fail("leads.capture.err.anonymized");
        // A closed or converted secondary would vanish from the lists and reports together with its Won outcome and conversion link.
        if (secondary.IsClosed || secondary.ConvertedBookingId != null || secondary.ConvertedLeaseId != null || secondary.ConvertedServiceRequestId != null)
            return LeadResult.Fail("leads.err.mergeClosed");
        // A closed or converted PRIMARY would hide the open secondary and its work, and later submissions would not find an open lead.
        if (primary.IsClosed || primary.ConvertedBookingId != null || primary.ConvertedLeaseId != null || primary.ConvertedServiceRequestId != null)
            return LeadResult.Fail("leads.err.mergeClosed");

        var now = DateTime.UtcNow;
        var marker = new MergeMarker { MergedFromLeadId = secondary.Id, SecondaryNextFollowUpAt = secondary.NextFollowUpAt };
        marker.Before = FieldSnapshot.From(primary);

        // Step 1: take the secondary out of the open-lead unique indexes BEFORE the primary may adopt its contact keys.
        secondary.MergedIntoLeadId = primary.Id;
        secondary.MergedAt = now;
        secondary.NextFollowUpAt = null;
        await _db.SaveChangesAsync(ct);

        // Chain repair: leads that were merged into the secondary earlier now belong to the primary, otherwise their contact keys
        // would stop resolving to an open lead (and duplicates would be created again). Recorded so Unmerge can restore them.
        var absorbed = await _db.Leads.IgnoreQueryFilters().Where(x => x.MergedIntoLeadId == secondary.Id).ToListAsync(ct);
        foreach (var x in absorbed) { marker.RepointedLeadIds.Add(x.Id); x.MergedIntoLeadId = primary.Id; }

        // Step 2: re-point everything that belongs to the secondary.
        var activities = await _db.LeadActivities.Where(a => a.LeadId == secondary.Id).ToListAsync(ct);
        foreach (var a in activities) { marker.ActivityIds.Add(a.Id); a.LeadId = primary.Id; }

        var tasks = await _db.LeadTasks.Where(t => t.LeadId == secondary.Id).ToListAsync(ct);
        foreach (var t in tasks) { marker.TaskIds.Add(t.Id); t.LeadId = primary.Id; }

        var documents = await _db.LeadDocuments.Where(d => d.LeadId == secondary.Id).ToListAsync(ct);
        foreach (var d in documents) { marker.DocumentIds.Add(d.Id); d.LeadId = primary.Id; }

        var consents = await _db.LeadConsents.Where(c => c.LeadId == secondary.Id).ToListAsync(ct);
        foreach (var c in consents) { marker.ConsentIds.Add(c.Id); c.LeadId = primary.Id; }

        var histories = await _db.LeadSourceHistories.Where(h => h.LeadId == secondary.Id).ToListAsync(ct);
        foreach (var h in histories) { marker.HistoryIds.Add(h.Id); h.LeadId = primary.Id; }

        var primaryTagIds = (await _db.LeadTagMaps.Where(m => m.LeadId == primary.Id).Select(m => m.TagId).ToListAsync(ct)).ToHashSet();
        var secondaryTags = await _db.LeadTagMaps.Where(m => m.LeadId == secondary.Id).ToListAsync(ct);
        foreach (var m in secondaryTags)
        {
            marker.TagIds.Add(m.TagId);
            if (primaryTagIds.Add(m.TagId))
            {
                marker.AddedPrimaryTagIds.Add(m.TagId);
                _db.LeadTagMaps.Add(new LeadTagMap { LeadId = primary.Id, TagId = m.TagId, CreatedByUserId = actor });
            }
            _db.LeadTagMaps.Remove(m);
        }

        // Step 3: fill the gaps of the primary (never overwrite) and combine the timers.
        primary.DuplicateCount += secondary.DuplicateCount + 1;
        marker.DuplicateCountMoved = secondary.DuplicateCount + 1;
        if (string.IsNullOrWhiteSpace(primary.Name)) primary.Name = secondary.Name;
        if (primary.NormalizedPhone == null && secondary.NormalizedPhone != null && !await KeyHeldByOtherAsync(true, secondary.NormalizedPhone, primary.Id, secondary.Id, ct))
        {
            primary.Phone = secondary.Phone;
            primary.NormalizedPhone = secondary.NormalizedPhone;
            marker.CopiedPhone = true;
        }
        if (primary.NormalizedEmail == null && secondary.NormalizedEmail != null && !await KeyHeldByOtherAsync(false, secondary.NormalizedEmail, primary.Id, secondary.Id, ct))
        {
            primary.Email = secondary.Email;
            primary.NormalizedEmail = secondary.NormalizedEmail;
            marker.CopiedEmail = true;
        }
        primary.AlternatePhone ??= secondary.AlternatePhone;
        if (primary.InterestType == LeadInterestType.Unknown) primary.InterestType = secondary.InterestType;
        primary.PropertyId ??= secondary.PropertyId;
        primary.ProjectId ??= secondary.ProjectId;
        primary.ServiceItemId ??= secondary.ServiceItemId;
        primary.BudgetMin ??= secondary.BudgetMin;
        primary.BudgetMax ??= secondary.BudgetMax;
        primary.PreferredArea ??= secondary.PreferredArea;
        primary.Message ??= secondary.Message;
        primary.ExpectedValue ??= secondary.ExpectedValue;
        primary.UserId ??= secondary.UserId;
        if (secondary.FirstResponseAt.HasValue && (!primary.FirstResponseAt.HasValue || secondary.FirstResponseAt < primary.FirstResponseAt))
            primary.FirstResponseAt = secondary.FirstResponseAt;
        if (secondary.LastActivityAt > primary.LastActivityAt) primary.LastActivityAt = secondary.LastActivityAt;
        if (marker.SecondaryNextFollowUpAt.HasValue && (!primary.NextFollowUpAt.HasValue || marker.SecondaryNextFollowUpAt < primary.NextFollowUpAt))
            primary.NextFollowUpAt = marker.SecondaryNextFollowUpAt;
        if (secondary.ConsentGiven && !primary.ConsentGiven) { primary.ConsentGiven = true; primary.ConsentAt = secondary.ConsentAt; }
        marker.After = FieldSnapshot.From(primary);

        // Step 4: the timeline rows on both sides (the secondary's own row is added after the move so it stays on the secondary).
        await _activities.AddAsync(new LeadActivityRequest
        {
            LeadId = primary.Id,
            Type = LeadActivityType.Merged,
            Title = "Lead merged into this lead",
            Body = secondary.ReferenceNo + " -> " + primary.ReferenceNo,
            DataJson = JsonSerializer.Serialize(marker, Json),
            ActorUserId = actor
        }, false, ct);
        await _activities.AddAsync(new LeadActivityRequest
        {
            LeadId = secondary.Id,
            Type = LeadActivityType.Merged,
            Title = "Merged into another lead",
            Body = secondary.ReferenceNo + " -> " + primary.ReferenceNo,
            ActorUserId = actor
        }, false, ct);

        // Activities are append-only; moving their LeadId is the one rewrite a manual merge needs (the flag only lives for this save).
        _db.AllowLeadActivityRewrite = true;
        try { await _db.SaveChangesAsync(ct); }
        finally { _db.AllowLeadActivityRewrite = false; }

        if (tx != null) await tx.CommitAsync(ct);
        await _audit.LogAsync("LeadMerge", "Lead", primary.Id.ToString(), $"Lead {secondary.ReferenceNo} merged into {primary.ReferenceNo}");
        return LeadResult.Ok(primary.Id);
    }

    private Task<bool> KeyHeldByOtherAsync(bool phone, string key, int ignoreA, int ignoreB, CancellationToken ct) =>
        phone
            ? _db.Leads.AnyAsync(o => o.Id != ignoreA && o.Id != ignoreB && !o.IsClosed && o.MergedIntoLeadId == null && o.AnonymizedAt == null && o.NormalizedPhone == key, ct)
            : _db.Leads.AnyAsync(o => o.Id != ignoreA && o.Id != ignoreB && !o.IsClosed && o.MergedIntoLeadId == null && o.AnonymizedAt == null && o.NormalizedEmail == key, ct);

    // ------------------------------------------------------------------ unmerge

    public async Task<LeadResult> UnmergeAsync(int secondaryLeadId, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        try
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(() => UnmergeCoreAsync(secondaryLeadId, scope, actorUserId, ct));
        }
        catch (DbUpdateException ex)
        {
            _db.ChangeTracker.Clear();
            _log.LogWarning("Lead unmerge failed: {Type}", ex.GetType().Name);
            return LeadResult.Fail("leads.err.saveConflict");
        }
    }

    private async Task<LeadResult> UnmergeCoreAsync(int secondaryId, LeadScope scope, string actor, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;

        var secondary = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == secondaryId && l.MergedIntoLeadId != null, ct);
        if (secondary == null) return LeadResult.Fail("leads.err.notFound");
        var primaryId = secondary.MergedIntoLeadId!.Value;
        var primary = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == primaryId, ct);
        if (primary == null) return LeadResult.Fail("leads.err.notFound");

        var needle = "\"mergedFromLeadId\":" + secondary.Id + ",";
        var markerRow = await _db.LeadActivities.AsNoTracking()
            .Where(a => a.LeadId == primary.Id && a.Type == LeadActivityType.Merged && a.DataJson != null && a.DataJson.Contains(needle))
            .OrderByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        MergeMarker? marker = null;
        if (markerRow?.DataJson != null)
        {
            try { marker = JsonSerializer.Deserialize<MergeMarker>(markerRow.DataJson, Json); }
            catch (JsonException) { marker = null; }
        }
        // Without a readable marker nothing can be given back exactly: refuse instead of producing a hollow, unrecoverable lead.
        if (marker == null || primary.AnonymizedAt != null || secondary.AnonymizedAt != null)
            return LeadResult.Fail("leads.err.unmergeUnavailable");

        var phoneCopied = marker.CopiedPhone && primary.NormalizedPhone != null && primary.NormalizedPhone == secondary.NormalizedPhone;
        var emailCopied = marker.CopiedEmail && primary.NormalizedEmail != null && primary.NormalizedEmail == secondary.NormalizedEmail;

        // The secondary can only come back as an OPEN lead when nobody else holds its contact keys now.
        if (!secondary.IsClosed && secondary.AnonymizedAt == null)
        {
            var sp = secondary.NormalizedPhone;
            var se = secondary.NormalizedEmail;
            var holders = await _db.Leads.AsNoTracking().Where(o => o.Id != secondary.Id && !o.IsClosed && o.MergedIntoLeadId == null && o.AnonymizedAt == null
                && ((sp != null && o.NormalizedPhone == sp) || (se != null && o.NormalizedEmail == se))).ToListAsync(ct);
            // A key the primary only adopted from this secondary is given back below, so it is not a conflict.
            var real = holders.Any(h => h.Id != primary.Id
                || (!phoneCopied && sp != null && h.NormalizedPhone == sp)
                || (!emailCopied && se != null && h.NormalizedEmail == se));
            if (real) return LeadResult.Fail("leads.err.unmergeConflict");
        }

        // Step 1: the primary gives back the keys it adopted.
        if (phoneCopied) { primary.Phone = null; primary.NormalizedPhone = null; }
        if (emailCopied) { primary.Email = null; primary.NormalizedEmail = null; }
        primary.DuplicateCount = Math.Max(0, primary.DuplicateCount - marker.DuplicateCountMoved);
        if (marker.Before != null && marker.After != null) FieldSnapshot.Restore(primary, marker.Before, marker.After);
        if (marker.RepointedLeadIds.Count > 0)
        {
            var back = marker.RepointedLeadIds;
            foreach (var x in await _db.Leads.IgnoreQueryFilters().Where(x => back.Contains(x.Id) && x.MergedIntoLeadId == primary.Id).ToListAsync(ct))
                x.MergedIntoLeadId = secondary.Id;
        }
        await _db.SaveChangesAsync(ct);

        // Step 2: the secondary is a lead again and gets its records back.
        secondary.MergedIntoLeadId = null;
        secondary.MergedAt = null;
        secondary.NextFollowUpAt = marker.SecondaryNextFollowUpAt;

        if (marker.ActivityIds.Count > 0)
        {
            var ids = marker.ActivityIds;
            foreach (var a in await _db.LeadActivities.Where(a => ids.Contains(a.Id) && a.LeadId == primary.Id).ToListAsync(ct)) a.LeadId = secondary.Id;
        }
        if (marker.TaskIds.Count > 0)
        {
            var ids = marker.TaskIds;
            foreach (var t in await _db.LeadTasks.Where(t => ids.Contains(t.Id) && t.LeadId == primary.Id).ToListAsync(ct)) t.LeadId = secondary.Id;
        }
        if (marker.DocumentIds.Count > 0)
        {
            var ids = marker.DocumentIds;
            foreach (var d in await _db.LeadDocuments.Where(d => ids.Contains(d.Id) && d.LeadId == primary.Id).ToListAsync(ct)) d.LeadId = secondary.Id;
        }
        if (marker.ConsentIds.Count > 0)
        {
            var ids = marker.ConsentIds;
            foreach (var c in await _db.LeadConsents.Where(c => ids.Contains(c.Id) && c.LeadId == primary.Id).ToListAsync(ct)) c.LeadId = secondary.Id;
        }
        if (marker.HistoryIds.Count > 0)
        {
            var ids = marker.HistoryIds;
            foreach (var h in await _db.LeadSourceHistories.Where(h => ids.Contains(h.Id) && h.LeadId == primary.Id).ToListAsync(ct)) h.LeadId = secondary.Id;
        }
        if (marker.TagIds.Count > 0)
        {
            var have = (await _db.LeadTagMaps.Where(m => m.LeadId == secondary.Id).Select(m => m.TagId).ToListAsync(ct)).ToHashSet();
            foreach (var tagId in marker.TagIds)
                if (have.Add(tagId)) _db.LeadTagMaps.Add(new LeadTagMap { LeadId = secondary.Id, TagId = tagId, CreatedByUserId = actor });
        }
        if (marker.AddedPrimaryTagIds.Count > 0)
        {
            var added = marker.AddedPrimaryTagIds;
            _db.LeadTagMaps.RemoveRange(await _db.LeadTagMaps.Where(m => m.LeadId == primary.Id && added.Contains(m.TagId)).ToListAsync(ct));
        }

        // Activity times of both sides are recomputed from what each lead holds after the split (the moved rows are saved first).
        _db.AllowLeadActivityRewrite = true;
        try { await _db.SaveChangesAsync(ct); }
        finally { _db.AllowLeadActivityRewrite = false; }
        var secLast = await _db.LeadActivities.Where(a => a.LeadId == secondary.Id).MaxAsync(a => (DateTime?)a.OccurredAt, ct);
        if (secLast.HasValue) secondary.LastActivityAt = secLast.Value;
        var priLast = await _db.LeadActivities.Where(a => a.LeadId == primary.Id).MaxAsync(a => (DateTime?)a.OccurredAt, ct);
        if (priLast.HasValue) primary.LastActivityAt = priLast.Value;

        await _activities.AddAsync(new LeadActivityRequest
        {
            LeadId = secondary.Id, Type = LeadActivityType.Unmerged, Title = "Merge undone",
            Body = secondary.ReferenceNo + " <- " + primary.ReferenceNo, ActorUserId = actor
        }, false, ct);
        await _activities.AddAsync(new LeadActivityRequest
        {
            LeadId = primary.Id, Type = LeadActivityType.Unmerged, Title = "Merge undone",
            Body = secondary.ReferenceNo + " <- " + primary.ReferenceNo, ActorUserId = actor
        }, false, ct);

        _db.AllowLeadActivityRewrite = true;
        try { await _db.SaveChangesAsync(ct); }
        finally { _db.AllowLeadActivityRewrite = false; }

        if (tx != null) await tx.CommitAsync(ct);
        await _audit.LogAsync("LeadUnmerge", "Lead", secondary.Id.ToString(), $"Lead {secondary.ReferenceNo} restored from {primary.ReferenceNo}");
        return LeadResult.Ok(secondary.Id);
    }
}
