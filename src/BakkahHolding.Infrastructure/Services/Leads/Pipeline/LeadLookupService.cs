using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Pipeline;

/// <summary>
/// LM2: admin CRUD and cached-free reads for pipeline stages, sources, lost reasons and tags. All names are bilingual
/// (NameEn required, NameBn optional). Colors are design token names only (LeadColorTokens). Business failures are
/// LeadResult keys (shared leads.err.* or leads.pipeline.err.*), never exceptions.
/// </summary>
public sealed class LeadLookupService : ILeadLookupService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuditLogService _audit;

    public LeadLookupService(ApplicationDbContext db, IAuditLogService audit)
    {
        _db = db;
        _audit = audit;
    }

    // ----------------------------------------------------------------------------------------------- stages
    public async Task<IReadOnlyList<LeadStage>> GetStagesAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var q = _db.LeadStages.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(s => s.IsActive);
        return await q.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
    }

    public Task<LeadStage?> GetStageAsync(int id, CancellationToken ct = default) =>
        _db.LeadStages.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);

    public async Task<LeadStage?> GetDefaultStageAsync(CancellationToken ct = default)
    {
        var stage = await _db.LeadStages.AsNoTracking()
            .Where(s => s.IsActive && s.Type == LeadStageType.Open && s.IsDefault)
            .OrderBy(s => s.SortOrder).FirstOrDefaultAsync(ct);
        return stage ?? await _db.LeadStages.AsNoTracking()
            .Where(s => s.IsActive && s.Type == LeadStageType.Open)
            .OrderBy(s => s.SortOrder).FirstOrDefaultAsync(ct);
    }

    public async Task<LeadResult> SaveStageAsync(LeadStage stage, string actorUserId, CancellationToken ct = default)
    {
        var nameEn = Clean(stage.NameEn, 100);
        if (string.IsNullOrEmpty(nameEn)) return LeadResult.Fail("leads.pipeline.err.nameRequired");
        var nameBn = CleanOrNull(stage.NameBn, 100);
        if (nameBn == null) return LeadResult.Fail("leads.pipeline.err.nameBnRequired");
        if (stage.WinProbability is < 0 or > 100) return LeadResult.Fail("leads.pipeline.err.winRange");
        // Two stages with the same label would show as identical columns and report rows (deleted stages are filtered out).
        var stageId = stage.Id;
        var lowerEn = nameEn.ToLower();
        var lowerBn = nameBn.ToLower();
        if (await _db.LeadStages.AnyAsync(s => s.Id != stageId && (s.NameEn.ToLower() == lowerEn || (s.NameBn != null && s.NameBn.ToLower() == lowerBn)), ct))
            return LeadResult.Fail("leads.pipeline.err.nameDuplicate");
        var color = LeadColorTokens.IsValid(stage.ColorToken) ? stage.ColorToken : "neutral";
        var probability = stage.WinProbability;

        LeadStage entity;
        var isNew = stage.Id == 0;
        if (isNew)
        {
            entity = new LeadStage { Code = await UniqueStageCodeAsync(nameEn, ct), IsSystem = false };
            entity.Type = Enum.IsDefined(stage.Type) ? stage.Type : LeadStageType.Open;
            _db.LeadStages.Add(entity);
            var max = await _db.LeadStages.IgnoreQueryFilters().MaxAsync(s => (int?)s.SortOrder, ct) ?? 0;
            entity.SortOrder = stage.SortOrder > 0 ? stage.SortOrder : max + 10;
        }
        else
        {
            entity = await _db.LeadStages.FirstOrDefaultAsync(s => s.Id == stage.Id, ct) ?? null!;
            if (entity == null) return LeadResult.Fail("leads.err.stageNotFound");
            if (stage.SortOrder > 0) entity.SortOrder = stage.SortOrder;

            // The type of a stage drives Lead.IsClosed (and the duplicate indexes): never flip it under existing leads.
            if (Enum.IsDefined(stage.Type) && stage.Type != entity.Type)
            {
                if (entity.IsSystem) return LeadResult.Fail("leads.pipeline.err.systemStageType");
                if (await _db.Leads.IgnoreQueryFilters().AnyAsync(l => l.StageId == entity.Id, ct))
                    return LeadResult.Fail("leads.pipeline.err.stageTypeInUse");
                entity.Type = stage.Type;
            }

            if (!stage.IsActive && entity.IsActive)
            {
                if (entity.IsSystem && (entity.Code == LeadStageCodes.Won || entity.Code == LeadStageCodes.Lost || entity.Code == LeadStageCodes.New))
                    return LeadResult.Fail("leads.err.systemStage");
                if (await _db.Leads.IgnoreQueryFilters().AnyAsync(l => l.StageId == entity.Id, ct))
                    return LeadResult.Fail("leads.err.stageInUse");
                if (await IsLastActiveOfTypeAsync(entity, ct)) return LeadResult.Fail("leads.pipeline.err.lastTerminal");
            }
        }

        entity.NameEn = nameEn;
        entity.NameBn = nameBn;
        entity.ColorToken = color;
        entity.IsActive = isNew ? true : stage.IsActive;
        entity.WinProbability = entity.Type switch { LeadStageType.Won => 100, LeadStageType.Lost => 0, _ => probability };
        entity.UpdatedAt = isNew ? null : DateTime.UtcNow;

        // Exactly one default: only an active Open stage can be it.
        var wantsDefault = stage.IsDefault && entity.Type == LeadStageType.Open && entity.IsActive;
        if (wantsDefault)
        {
            var others = await _db.LeadStages.Where(s => s.IsDefault && s.Id != entity.Id).ToListAsync(ct);
            foreach (var o in others) o.IsDefault = false;
            entity.IsDefault = true;
        }
        else if (entity.IsDefault && (entity.Type != LeadStageType.Open || !entity.IsActive || !stage.IsDefault))
        {
            // Give up the default only when another eligible stage takes over.
            var next = await _db.LeadStages
                .Where(s => s.Id != entity.Id && s.IsActive && s.Type == LeadStageType.Open)
                .OrderBy(s => s.SortOrder).FirstOrDefaultAsync(ct);
            if (next == null) return LeadResult.Fail("leads.pipeline.err.defaultRequired");
            entity.IsDefault = false;
            next.IsDefault = true;
        }

        await _db.SaveChangesAsync(ct);
        await EnsureDefaultStageAsync(ct);
        await _audit.LogAsync(isNew ? "LeadStageCreated" : "LeadStageUpdated", nameof(LeadStage), entity.Id.ToString(), "Lead pipeline stage saved: " + entity.Code);
        return LeadResult.Ok(entity.Id);
    }

    public async Task<LeadResult> DeleteStageAsync(int id, int reassignToStageId, string actorUserId, CancellationToken ct = default)
    {
        var stage = await _db.LeadStages.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (stage == null) return LeadResult.Fail("leads.err.stageNotFound");
        if (stage.IsSystem) return LeadResult.Fail("leads.err.systemStage");
        if (await IsLastActiveOfTypeAsync(stage, ct)) return LeadResult.Fail("leads.pipeline.err.lastTerminal");

        var inUse = await _db.Leads.IgnoreQueryFilters().AnyAsync(l => l.StageId == id, ct);
        LeadStage? target = null;
        if (inUse)
        {
            if (reassignToStageId == id) return LeadResult.Fail("leads.err.stageInUse");
            target = await _db.LeadStages.FirstOrDefaultAsync(s => s.Id == reassignToStageId && s.IsActive, ct);
            if (target == null) return LeadResult.Fail("leads.err.stageNotFound");
            // Same type keeps IsClosed / ClosedAt / lost reasons valid for every moved lead.
            if (target.Type != stage.Type) return LeadResult.Fail("leads.pipeline.err.reassignTypeMismatch");
        }

        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;
            var now = DateTime.UtcNow;
            if (target != null)
            {
                var leads = await _db.Leads.IgnoreQueryFilters().Where(l => l.StageId == id).ToListAsync(ct);
                foreach (var l in leads)
                {
                    l.StageId = target.Id;
                    l.StageEnteredAt = now;
                    l.UpdatedAt = now;
                }
            }
            if (stage.IsDefault && target != null && target.Type == LeadStageType.Open)
            {
                stage.IsDefault = false;
                target.IsDefault = true;
            }
            stage.IsDeleted = true;
            stage.IsActive = false;
            stage.IsDefault = false;
            stage.DeletedAt = now;
            stage.DeletedBy = actorUserId;
            await _db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
        });

        await EnsureDefaultStageAsync(ct);
        await _audit.LogAsync("LeadStageDeleted", nameof(LeadStage), id.ToString(), "Lead pipeline stage deleted: " + stage.Code,
            new { reassignedTo = target?.Id });
        return LeadResult.Ok(id);
    }

    public async Task<LeadResult> ReorderStagesAsync(IReadOnlyList<int> orderedStageIds, string actorUserId, CancellationToken ct = default)
    {
        if (orderedStageIds == null || orderedStageIds.Count == 0) return LeadResult.Ok();
        var ids = orderedStageIds.Distinct().ToList();
        var stages = await _db.LeadStages.Where(s => ids.Contains(s.Id)).ToListAsync(ct);
        var position = 0;
        foreach (var id in ids)
        {
            var s = stages.FirstOrDefault(x => x.Id == id);
            if (s == null) continue;
            position += 10;
            if (s.SortOrder != position) { s.SortOrder = position; s.UpdatedAt = DateTime.UtcNow; }
        }
        // Stages that were not listed keep their relative order after the listed ones.
        var rest = await _db.LeadStages.Where(s => !ids.Contains(s.Id)).OrderBy(s => s.SortOrder).ToListAsync(ct);
        foreach (var s in rest) { position += 10; s.SortOrder = position; }
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("LeadStagesReordered", nameof(LeadStage), null, "Lead pipeline stages reordered");
        return LeadResult.Ok();
    }

    private async Task<bool> IsLastActiveOfTypeAsync(LeadStage stage, CancellationToken ct)
    {
        if (stage.Type == LeadStageType.Open) return false;
        var type = stage.Type;
        return !await _db.LeadStages.AnyAsync(s => s.Id != stage.Id && s.IsActive && s.Type == type, ct);
    }

    /// <summary>Repairs the invariant "exactly one active Open default stage" after any change.</summary>
    private async Task EnsureDefaultStageAsync(CancellationToken ct)
    {
        var open = await _db.LeadStages.Where(s => s.IsActive && s.Type == LeadStageType.Open).OrderBy(s => s.SortOrder).ToListAsync(ct);
        if (open.Count == 0) return;
        var defaults = open.Where(s => s.IsDefault).ToList();
        if (defaults.Count == 1) return;
        var keep = defaults.FirstOrDefault() ?? open[0];
        foreach (var s in open) s.IsDefault = s.Id == keep.Id;
        await _db.SaveChangesAsync(ct);
    }

    private async Task<string> UniqueStageCodeAsync(string nameEn, CancellationToken ct)
    {
        var baseCode = Slug(nameEn, 36);
        var code = baseCode;
        var n = 1;
        while (await _db.LeadStages.AnyAsync(s => s.Code == code, ct))
        {
            n++;
            code = baseCode + "-" + n;
        }
        return code;
    }

    // ----------------------------------------------------------------------------------------------- sources
    public async Task<IReadOnlyList<LeadSource>> GetSourcesAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var q = _db.LeadSources.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(s => s.IsActive);
        return await q.OrderBy(s => s.SortOrder).ThenBy(s => s.NameEn).ToListAsync(ct);
    }

    public Task<LeadSource?> GetSourceByCodeAsync(string code, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(code)
            ? Task.FromResult<LeadSource?>(null)
            : _db.LeadSources.AsNoTracking().FirstOrDefaultAsync(s => s.Code == code, ct);

    public async Task<LeadResult> SaveSourceAsync(LeadSource source, string actorUserId, CancellationToken ct = default)
    {
        var nameEn = Clean(source.NameEn, 100);
        if (string.IsNullOrEmpty(nameEn)) return LeadResult.Fail("leads.pipeline.err.nameRequired");
        var nameBn = CleanOrNull(source.NameBn, 100);
        var kind = Enum.IsDefined(source.Kind) ? source.Kind : LeadSourceKind.Other;

        LeadSource entity;
        var isNew = source.Id == 0;
        if (isNew)
        {
            var baseCode = Slug(nameEn, 36);
            var code = baseCode;
            var n = 1;
            while (await _db.LeadSources.AnyAsync(s => s.Code == code, ct)) { n++; code = baseCode + "-" + n; }
            entity = new LeadSource { Code = code, IsSystem = false, Kind = kind };
            var max = await _db.LeadSources.IgnoreQueryFilters().MaxAsync(s => (int?)s.SortOrder, ct) ?? 0;
            entity.SortOrder = source.SortOrder > 0 ? source.SortOrder : max + 10;
            _db.LeadSources.Add(entity);
        }
        else
        {
            entity = await _db.LeadSources.FirstOrDefaultAsync(s => s.Id == source.Id, ct) ?? null!;
            if (entity == null) return LeadResult.Fail("leads.pipeline.err.sourceNotFound");
            if (!entity.IsSystem) entity.Kind = kind;
            if (source.SortOrder > 0) entity.SortOrder = source.SortOrder;
            entity.UpdatedAt = DateTime.UtcNow;
            // Code paths depend on system sources (website forms, quick add, import): they can be renamed, never switched off.
            if (entity.IsSystem && !source.IsActive) return LeadResult.Fail("leads.pipeline.err.systemSource");
        }
        entity.NameEn = nameEn;
        entity.NameBn = nameBn;
        entity.IsActive = isNew ? true : source.IsActive;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync(isNew ? "LeadSourceCreated" : "LeadSourceUpdated", nameof(LeadSource), entity.Id.ToString(), "Lead source saved: " + entity.Code);
        return LeadResult.Ok(entity.Id);
    }

    public async Task<LeadResult> DeleteSourceAsync(int id, string actorUserId, CancellationToken ct = default)
    {
        var entity = await _db.LeadSources.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (entity == null) return LeadResult.Fail("leads.pipeline.err.sourceNotFound");
        if (entity.IsSystem) return LeadResult.Fail("leads.pipeline.err.systemSource");
        var used = await _db.Leads.IgnoreQueryFilters().AnyAsync(l => l.SourceId == id, ct)
                   || await _db.LeadSourceHistories.AnyAsync(h => h.SourceId == id, ct);
        if (used) return LeadResult.Fail("leads.pipeline.err.sourceInUse");
        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.DeletedAt = DateTime.UtcNow;
        entity.DeletedBy = actorUserId;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("LeadSourceDeleted", nameof(LeadSource), id.ToString(), "Lead source deleted: " + entity.Code);
        return LeadResult.Ok(id);
    }

    // ----------------------------------------------------------------------------------------------- lost reasons
    public async Task<IReadOnlyList<LeadLostReason>> GetLostReasonsAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var q = _db.LeadLostReasons.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(r => r.IsActive);
        return await q.OrderBy(r => r.SortOrder).ThenBy(r => r.NameEn).ToListAsync(ct);
    }

    public async Task<LeadResult> SaveLostReasonAsync(LeadLostReason reason, string actorUserId, CancellationToken ct = default)
    {
        var nameEn = Clean(reason.NameEn, 100);
        if (string.IsNullOrEmpty(nameEn)) return LeadResult.Fail("leads.pipeline.err.nameRequired");
        var nameBn = CleanOrNull(reason.NameBn, 100);

        LeadLostReason entity;
        var isNew = reason.Id == 0;
        if (isNew)
        {
            entity = new LeadLostReason();
            var max = await _db.LeadLostReasons.IgnoreQueryFilters().MaxAsync(r => (int?)r.SortOrder, ct) ?? 0;
            entity.SortOrder = reason.SortOrder > 0 ? reason.SortOrder : max + 10;
            _db.LeadLostReasons.Add(entity);
        }
        else
        {
            entity = await _db.LeadLostReasons.FirstOrDefaultAsync(r => r.Id == reason.Id, ct) ?? null!;
            if (entity == null) return LeadResult.Fail("leads.pipeline.err.lostReasonNotFound");
            if (reason.SortOrder > 0) entity.SortOrder = reason.SortOrder;
            entity.UpdatedAt = DateTime.UtcNow;
        }
        entity.NameEn = nameEn;
        entity.NameBn = nameBn;
        entity.IsActive = isNew ? true : reason.IsActive;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync(isNew ? "LeadLostReasonCreated" : "LeadLostReasonUpdated", nameof(LeadLostReason), entity.Id.ToString(), "Lead lost reason saved");
        return LeadResult.Ok(entity.Id);
    }

    public async Task<LeadResult> DeleteLostReasonAsync(int id, string actorUserId, CancellationToken ct = default)
    {
        var entity = await _db.LeadLostReasons.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (entity == null) return LeadResult.Fail("leads.pipeline.err.lostReasonNotFound");
        // Reports group by reason: a reason that was used is deactivated, not deleted.
        if (await _db.Leads.IgnoreQueryFilters().AnyAsync(l => l.LostReasonId == id, ct))
            return LeadResult.Fail("leads.pipeline.err.lostReasonInUse");
        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.DeletedAt = DateTime.UtcNow;
        entity.DeletedBy = actorUserId;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("LeadLostReasonDeleted", nameof(LeadLostReason), id.ToString(), "Lead lost reason deleted");
        return LeadResult.Ok(id);
    }

    // ----------------------------------------------------------------------------------------------- tags
    public async Task<IReadOnlyList<LeadTag>> GetTagsAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var q = _db.LeadTags.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(t => t.IsActive);
        return await q.OrderBy(t => t.NameEn).ToListAsync(ct);
    }

    public async Task<LeadResult> SaveTagAsync(LeadTag tag, string actorUserId, CancellationToken ct = default)
    {
        var nameEn = Clean(tag.NameEn, 60);
        if (string.IsNullOrEmpty(nameEn)) return LeadResult.Fail("leads.pipeline.err.nameRequired");
        var nameBn = CleanOrNull(tag.NameBn, 60);
        var color = LeadColorTokens.IsValid(tag.ColorToken) ? tag.ColorToken : "neutral";

        // Unique among live tags (case-insensitive in SQL Server collation; compare in lower case for InMemory too).
        var lower = nameEn.ToLowerInvariant();
        if (await _db.LeadTags.AnyAsync(t => t.Id != tag.Id && t.NameEn.ToLower() == lower, ct))
            return LeadResult.Fail("leads.pipeline.err.duplicateName");

        LeadTag entity;
        var isNew = tag.Id == 0;
        if (isNew)
        {
            entity = new LeadTag();
            _db.LeadTags.Add(entity);
        }
        else
        {
            entity = await _db.LeadTags.FirstOrDefaultAsync(t => t.Id == tag.Id, ct) ?? null!;
            if (entity == null) return LeadResult.Fail("leads.pipeline.err.tagNotFound");
            entity.UpdatedAt = DateTime.UtcNow;
        }
        entity.NameEn = nameEn;
        entity.NameBn = nameBn;
        entity.ColorToken = color;
        entity.IsActive = isNew ? true : tag.IsActive;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync(isNew ? "LeadTagCreated" : "LeadTagUpdated", nameof(LeadTag), entity.Id.ToString(), "Lead tag saved");
        return LeadResult.Ok(entity.Id);
    }

    public async Task<LeadResult> DeleteTagAsync(int id, string actorUserId, CancellationToken ct = default)
    {
        var entity = await _db.LeadTags.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (entity == null) return LeadResult.Fail("leads.pipeline.err.tagNotFound");
        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;
            var maps = await _db.LeadTagMaps.Where(m => m.TagId == id).ToListAsync(ct);
            _db.LeadTagMaps.RemoveRange(maps);
            entity.IsDeleted = true;
            entity.IsActive = false;
            entity.DeletedAt = DateTime.UtcNow;
            entity.DeletedBy = actorUserId;
            await _db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
        });
        await _audit.LogAsync("LeadTagDeleted", nameof(LeadTag), id.ToString(), "Lead tag deleted");
        return LeadResult.Ok(id);
    }

    // ----------------------------------------------------------------------------------------------- helpers
    private static string Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim()) if (!char.IsControl(ch)) sb.Append(ch);
        var text = sb.ToString().Trim();
        return text.Length > max ? text[..max] : text;
    }

    private static string? CleanOrNull(string? value, int max)
    {
        var text = Clean(value, max);
        return text.Length == 0 ? null : text;
    }

    private static string Slug(string name, int max)
    {
        var s = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (s.Length == 0) s = "item-" + Guid.NewGuid().ToString("N")[..8];
        return s.Length > max ? s[..max].Trim('-') : s;
    }
}
