using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Insights;

/// <summary>
/// LM5 scoring engine. The score is a PURE function of the lead state and the active rules, so recomputing is idempotent:
/// base points = sum of the rule points that currently hold (repeating rules count min(occurrences, MaxApplications) times)
/// + the built-in duplicate bump (DuplicateCount x LeadSettings.DuplicateScoreBump, capped at 10 duplicates).
/// Clamped to 0..100. Temperature comes from the Warm / Hot thresholds. A manual override (ScoreIsManual) is never overwritten.
/// </summary>
public sealed class LeadScoringService : ILeadScoringService, ILeadScoreExplainer
{
    private const int MaxDuplicateBumps = 10;

    /// <summary>Human contact that counts for the "activity logged" rule.</summary>
    private static readonly LeadActivityType[] HumanActivityTypes =
    {
        LeadActivityType.Call, LeadActivityType.Email, LeadActivityType.EmailInbound, LeadActivityType.WhatsAppManual,
        LeadActivityType.Meeting, LeadActivityType.SiteVisit
    };

    private readonly ApplicationDbContext _db;
    private readonly ILeadSettingsService _settings;
    private readonly ILeadActivityService _activities;
    private readonly IAuditLogService _audit;

    public LeadScoringService(ApplicationDbContext db, ILeadSettingsService settings, ILeadActivityService activities, IAuditLogService audit)
    {
        _db = db;
        _settings = settings;
        _activities = activities;
        _audit = audit;
    }

    // ------------------------------------------------------------------ scoring

    public async Task<LeadScoreResult> ScoreAsync(int leadId, LeadScoreTrigger trigger, CancellationToken ct = default)
    {
        var lead = await _db.Leads
            .Include(l => l.Source)
            .Include(l => l.Stage)
            .Include(l => l.TagMaps).ThenInclude(m => m.Tag)
            .FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return new LeadScoreResult(0, 0, LeadTemperature.Cold, Array.Empty<string>());
        if (lead.ScoreIsManual) return new LeadScoreResult(lead.Score, 0, lead.Temperature, Array.Empty<string>());

        var rules = await _db.LeadScoreRules.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct);
        var settings = await _settings.GetAsync(ct);
        var humanCount = await _db.LeadActivities.AsNoTracking()
            .CountAsync(a => a.LeadId == leadId && !a.IsSystem && HumanActivityTypes.Contains(a.Type), ct);

        return await ApplyAsync(lead, rules, settings, humanCount, trigger, ct);
    }

    private async Task<LeadScoreResult> ApplyAsync(Lead lead, IReadOnlyList<LeadScoreRule> rules, LeadSettingsModel settings,
        int humanActivityCount, LeadScoreTrigger trigger, CancellationToken ct)
    {
        var items = Evaluate(lead, rules, settings, humanActivityCount);
        var raw = items.Sum(i => i.Points * i.Times);
        var applied = items.Select(i => i.Times > 1 ? $"{i.NameEn} x{i.Times}" : i.NameEn)
            .Select(n => n.StartsWith('@') ? "Duplicate submissions" : n).ToList();
        var score = Math.Clamp(raw, 0, 100);
        var temperature = TemperatureFor(score, settings);
        var oldScore = lead.Score;
        var oldTemp = lead.Temperature;
        var delta = score - oldScore;

        if (delta == 0 && oldTemp == temperature)
            return new LeadScoreResult(score, 0, temperature, applied);

        lead.Score = score;
        lead.Temperature = temperature;
        lead.UpdatedAt = DateTime.UtcNow;

        if (delta != 0)
        {
            await _activities.AddAsync(new LeadActivityRequest
            {
                LeadId = lead.Id,
                Type = LeadActivityType.ScoreChanged,
                IsSystem = true,
                Title = $"Score {oldScore} -> {score}",
                Body = applied.Count == 0 ? null : string.Join(", ", applied),
                DataJson = JsonSerializer.Serialize(new { old = oldScore, @new = score, trigger = trigger.ToString(), auto = true })
            }, saveChanges: false, ct);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone else changed the lead at the same time. The next trigger re-scores from fresh state; keep the caller working.
            foreach (var entry in _db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged && e.Entity is Lead or LeadActivity).ToList())
                entry.State = EntityState.Detached;
            var current = await _db.Leads.AsNoTracking().Where(l => l.Id == lead.Id).Select(l => new { l.Score, l.Temperature }).FirstOrDefaultAsync(ct);
            return new LeadScoreResult(current?.Score ?? oldScore, 0, current?.Temperature ?? oldTemp, applied);
        }
        return new LeadScoreResult(score, delta, temperature, applied);
    }

    internal static LeadTemperature TemperatureFor(int score, LeadSettingsModel s) =>
        score >= s.HotScoreThreshold ? LeadTemperature.Hot : score >= s.WarmScoreThreshold ? LeadTemperature.Warm : LeadTemperature.Cold;

    /// <summary>Pure evaluation of the rules against the lead (Source, Stage and TagMaps.Tag must be loaded).</summary>
    internal static List<LeadScoreBreakdownItem> Evaluate(Lead lead, IReadOnlyList<LeadScoreRule> rules, LeadSettingsModel settings, int humanActivityCount)
    {
        var items = new List<LeadScoreBreakdownItem>();
        foreach (var rule in rules)
        {
            var times = Applications(rule, lead, humanActivityCount);
            if (times <= 0 || rule.Points == 0) continue;
            items.Add(new LeadScoreBreakdownItem(rule.NameEn, rule.NameBn, rule.Points, times));
        }

        var duplicates = Math.Min(Math.Max(lead.DuplicateCount, 0), MaxDuplicateBumps);
        if (duplicates > 0 && settings.DuplicateScoreBump > 0)
            items.Add(new LeadScoreBreakdownItem("@leads.insights.score.duplicates", null, settings.DuplicateScoreBump, duplicates));
        return items;
    }

    public async Task<LeadScoreExplanation?> ExplainAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Include(l => l.Source).Include(l => l.Stage)
            .Include(l => l.TagMaps).ThenInclude(m => m.Tag)
            .FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return null;
        var rules = await _db.LeadScoreRules.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct);
        var settings = await _settings.GetAsync(ct);
        var humanCount = await _db.LeadActivities.AsNoTracking()
            .CountAsync(a => a.LeadId == leadId && !a.IsSystem && HumanActivityTypes.Contains(a.Type), ct);
        var items = Evaluate(lead, rules, settings, humanCount);
        return new LeadScoreExplanation(Math.Clamp(items.Sum(i => i.Points * i.Times), 0, 100), items);
    }

    /// <summary>How many times the rule applies to the lead right now (0 = does not hold).</summary>
    private static int Applications(LeadScoreRule rule, Lead lead, int humanActivityCount)
    {
        var param = rule.Param?.Trim();
        var max = Math.Max(1, rule.MaxApplications);
        switch (rule.Condition)
        {
            case LeadScoreCondition.SourceIs:
                return !string.IsNullOrEmpty(param) && lead.Source != null
                    && string.Equals(lead.Source.Code, param, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            case LeadScoreCondition.InterestTypeIs:
                return Enum.TryParse<LeadInterestType>(param, true, out var interest) && lead.InterestType == interest ? 1 : 0;
            case LeadScoreCondition.TimelineIs:
                return Enum.TryParse<LeadTimeline>(param, true, out var timeline) && lead.Timeline == timeline ? 1 : 0;
            case LeadScoreCondition.BudgetAtLeast:
            {
                if (!decimal.TryParse(param, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)) return 0;
                var budget = Math.Max(lead.BudgetMax ?? 0m, lead.BudgetMin ?? 0m);
                return budget > 0 && budget >= amount ? 1 : 0;
            }
            case LeadScoreCondition.HasPhone:
                return lead.NormalizedPhone != null ? 1 : 0;
            case LeadScoreCondition.HasEmail:
                return lead.NormalizedEmail != null ? 1 : 0;
            case LeadScoreCondition.MessageContains:
            {
                if (string.IsNullOrEmpty(param) || string.IsNullOrEmpty(lead.Message)) return 0;
                var words = param.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return words.Any(w => lead.Message.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
            }
            case LeadScoreCondition.ActivityLogged:
                return Math.Min(humanActivityCount, max);
            case LeadScoreCondition.DuplicateSubmission:
                return Math.Min(Math.Max(lead.DuplicateCount, 0), max);
            case LeadScoreCondition.StageIs:
            {
                if (string.IsNullOrEmpty(param) || lead.Stage == null) return 0;
                return string.Equals(lead.Stage.Code, param, StringComparison.OrdinalIgnoreCase)
                    || (int.TryParse(param, out var stageId) && lead.StageId == stageId) ? 1 : 0;
            }
            case LeadScoreCondition.TagIs:
            {
                if (string.IsNullOrEmpty(param)) return 0;
                var hasId = int.TryParse(param, out var tagId);
                return lead.TagMaps.Any(m => (hasId && m.TagId == tagId)
                    || (m.Tag != null && string.Equals(m.Tag.NameEn, param, StringComparison.OrdinalIgnoreCase))) ? 1 : 0;
            }
            case LeadScoreCondition.HasPropertyOrProject:
                return lead.PropertyId != null || lead.ProjectId != null ? 1 : 0;
            default:
                return 0;
        }
    }

    // ------------------------------------------------------------------ manual override

    public async Task<LeadResult> SetManualAsync(int leadId, int? score, LeadTemperature? temperature, bool clearOverride,
        LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");

        if (clearOverride)
        {
            lead.ScoreIsManual = false;
            await _db.SaveChangesAsync(ct);
            await ScoreAsync(leadId, LeadScoreTrigger.Manual, ct);
            await AuditAsync("lead.score.override.cleared", lead, actorUserId);
            return LeadResult.Ok(leadId);
        }

        if (score == null && temperature == null) return LeadResult.Fail("leads.insights.err.nothingToSet");
        if (score is < 0 or > 100) return LeadResult.Fail("leads.insights.err.scoreRange");
        if (temperature != null && !Enum.IsDefined(temperature.Value)) return LeadResult.Fail("leads.insights.err.nothingToSet");

        var settings = await _settings.GetAsync(ct);
        var oldScore = lead.Score;
        var oldTemp = lead.Temperature;
        var newScore = score ?? lead.Score;
        var newTemp = temperature ?? (score.HasValue ? TemperatureFor(newScore, settings) : lead.Temperature);

        lead.Score = newScore;
        lead.Temperature = newTemp;
        // Only an explicit score locks the score; changing the temperature alone must not stop automatic scoring.
        if (score.HasValue) lead.ScoreIsManual = true;
        lead.UpdatedAt = DateTime.UtcNow;

        await _activities.AddAsync(new LeadActivityRequest
        {
            LeadId = lead.Id,
            Type = LeadActivityType.ScoreChanged,
            ActorUserId = actorUserId,
            Title = $"Score {oldScore} -> {newScore} (manual)",
            DataJson = JsonSerializer.Serialize(new { old = oldScore, @new = newScore, oldTemperature = oldTemp.ToString(), newTemperature = newTemp.ToString(), manual = true })
        }, saveChanges: false, ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return LeadResult.Fail("leads.err.saveConflict");
        }

        await AuditAsync("lead.score.override", lead, actorUserId);
        return LeadResult.Ok(leadId);
    }

    private Task AuditAsync(string action, Lead lead, string actorUserId) =>
        _audit.LogAsync(action, nameof(Lead), lead.Id.ToString(CultureInfo.InvariantCulture), $"Lead {lead.ReferenceNo}: {action}",
            null);

    // ------------------------------------------------------------------ rules CRUD

    public async Task<IReadOnlyList<LeadScoreRule>> GetRulesAsync(CancellationToken ct = default) =>
        await _db.LeadScoreRules.AsNoTracking().OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct);

    public Task<LeadScoreRule?> GetRuleAsync(int id, CancellationToken ct = default) =>
        _db.LeadScoreRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<LeadResult> SaveRuleAsync(LeadScoreRule rule, string actorUserId, CancellationToken ct = default)
    {
        var name = rule.NameEn?.Trim();
        if (string.IsNullOrEmpty(name)) return LeadResult.Fail("leads.insights.err.nameRequired");
        if (!Enum.IsDefined(rule.Condition)) return LeadResult.Fail("leads.insights.err.paramRequired");
        if (rule.Points is < -100 or > 100 || rule.Points == 0) return LeadResult.Fail("leads.insights.err.pointsRange");

        var param = rule.Param?.Trim();
        if (NeedsParam(rule.Condition))
        {
            if (string.IsNullOrEmpty(param)) return LeadResult.Fail("leads.insights.err.paramRequired");
            if (rule.Condition == LeadScoreCondition.BudgetAtLeast
                && (!decimal.TryParse(param, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0))
                return LeadResult.Fail("leads.insights.err.budgetInvalid");
            if (rule.Condition == LeadScoreCondition.InterestTypeIs && !Enum.TryParse<LeadInterestType>(param, true, out _))
                return LeadResult.Fail("leads.insights.err.paramRequired");
            if (rule.Condition == LeadScoreCondition.TimelineIs && !Enum.TryParse<LeadTimeline>(param, true, out _))
                return LeadResult.Fail("leads.insights.err.paramRequired");
        }
        else
        {
            param = null;
        }

        var repeating = rule.Condition is LeadScoreCondition.ActivityLogged or LeadScoreCondition.DuplicateSubmission;
        var maxApplications = repeating ? Math.Clamp(rule.MaxApplications, 1, 100) : 1;
        var nameBn = string.IsNullOrWhiteSpace(rule.NameBn) ? null : rule.NameBn.Trim();
        var sort = Math.Clamp(rule.SortOrder, 0, 100000);

        LeadScoreRule entity;
        if (rule.Id == 0)
        {
            entity = new LeadScoreRule();
            _db.LeadScoreRules.Add(entity);
        }
        else
        {
            var existing = await _db.LeadScoreRules.FirstOrDefaultAsync(r => r.Id == rule.Id, ct);
            if (existing == null) return LeadResult.Fail("leads.insights.err.ruleNotFound");
            entity = existing;
            entity.UpdatedAt = DateTime.UtcNow;
        }

        entity.NameEn = Cut(name, 150)!;
        entity.NameBn = Cut(nameBn, 150);
        entity.Condition = rule.Condition;
        entity.Param = Cut(param, 200);
        entity.Points = rule.Points;
        entity.MaxApplications = maxApplications;
        entity.SortOrder = sort;
        entity.IsActive = rule.IsActive;

        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync(rule.Id == 0 ? "lead.scorerule.created" : "lead.scorerule.updated", nameof(LeadScoreRule),
            entity.Id.ToString(CultureInfo.InvariantCulture), $"Score rule {entity.NameEn}", null);
        return LeadResult.Ok();
    }

    public async Task<LeadResult> DeleteRuleAsync(int id, string actorUserId, CancellationToken ct = default)
    {
        var rule = await _db.LeadScoreRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule == null) return LeadResult.Fail("leads.insights.err.ruleNotFound");
        rule.IsDeleted = true;
        rule.DeletedAt = DateTime.UtcNow;
        rule.DeletedBy = actorUserId;
        rule.IsActive = false;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("lead.scorerule.deleted", nameof(LeadScoreRule), id.ToString(CultureInfo.InvariantCulture),
            $"Score rule {rule.NameEn} deleted", null);
        return LeadResult.Ok();
    }

    public static bool NeedsParam(LeadScoreCondition c) => c is LeadScoreCondition.SourceIs or LeadScoreCondition.InterestTypeIs
        or LeadScoreCondition.TimelineIs or LeadScoreCondition.BudgetAtLeast or LeadScoreCondition.MessageContains
        or LeadScoreCondition.StageIs or LeadScoreCondition.TagIs;

    // ------------------------------------------------------------------ recompute

    public async Task<int> RecomputeAllAsync(CancellationToken ct = default)
    {
        var rules = await _db.LeadScoreRules.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct);
        var settings = await _settings.GetAsync(ct);
        var changed = 0;
        var lastId = 0;
        const int batch = 200;

        while (true)
        {
            var leads = await _db.Leads
                .Include(l => l.Source).Include(l => l.Stage)
                .Include(l => l.TagMaps).ThenInclude(m => m.Tag)
                .Where(l => l.Id > lastId && !l.IsClosed && !l.ScoreIsManual && l.MergedIntoLeadId == null)
                .OrderBy(l => l.Id).Take(batch).ToListAsync(ct);
            if (leads.Count == 0) break;
            lastId = leads[^1].Id;

            var ids = leads.Select(l => l.Id).ToList();
            var counts = await _db.LeadActivities.AsNoTracking()
                .Where(a => ids.Contains(a.LeadId) && !a.IsSystem && HumanActivityTypes.Contains(a.Type))
                .GroupBy(a => a.LeadId).Select(g => new { g.Key, N = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.N, ct);

            foreach (var lead in leads)
            {
                var result = await ApplyAsync(lead, rules, settings, counts.GetValueOrDefault(lead.Id), LeadScoreTrigger.Recompute, ct);
                if (result.Delta != 0) changed++;
            }

            // Keep the tracker small between batches (the scoring above already saved each lead).
            foreach (var entry in _db.ChangeTracker.Entries().Where(e => e.State == EntityState.Unchanged).ToList())
                entry.State = EntityState.Detached;
        }
        return changed;
    }

    private static string? Cut(string? s, int max) => s == null ? null : (s.Length <= max ? s : s[..max]);
}
