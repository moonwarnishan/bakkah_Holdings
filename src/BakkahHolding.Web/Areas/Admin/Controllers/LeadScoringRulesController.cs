using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Models.Leads.Insights;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM5 admin screen for the configurable scoring engine: rules (condition + parameter + points), the Warm / Hot thresholds
/// and a "recompute all" button. Business configuration only, nothing is seeded.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class LeadScoringRulesController : Controller
{
    private readonly ILeadScoringService _scoring;
    private readonly ILeadSettingsService _settings;
    private readonly ILeadLookupService _lookup;
    private readonly ILocalizer _l;

    public LeadScoringRulesController(ILeadScoringService scoring, ILeadSettingsService settings, ILeadLookupService lookup, ILocalizer l)
    {
        _scoring = scoring;
        _settings = settings;
        _lookup = lookup;
        _l = l;
    }

    // ------------------------------------------------------------------ list + thresholds

    [HttpGet]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Index()
    {
        var ct = HttpContext.RequestAborted;
        var rules = await _scoring.GetRulesAsync(ct);
        var options = await LoadOptionsAsync(ct);
        var settings = await _settings.GetAsync(ct);

        var rows = rules.Select(r =>
        {
            var (en, bn) = ParamLabel(r, options);
            return new LeadScoreRuleRow(r, en, bn);
        }).ToList();

        return View(new LeadScoringRulesIndexModel
        {
            Rules = rows,
            WarmScoreThreshold = settings.WarmScoreThreshold,
            HotScoreThreshold = settings.HotScoreThreshold
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> SaveThresholds(int warm, int hot)
    {
        if (warm is < 0 or > 100 || hot is < 0 or > 100 || hot < warm)
        {
            TempData["Error"] = "leads.insights.err.thresholds";
            return RedirectToAction(nameof(Index));
        }

        // The settings object is shared with other modules: change only the two fields this screen owns.
        var ct = HttpContext.RequestAborted;
        var model = await _settings.GetAsync(ct);
        model.WarmScoreThreshold = warm;
        model.HotScoreThreshold = hot;
        await _settings.SaveAsync(model, this.CurrentUserId(), ct);
        TempData["Success"] = "leads.insights.rules.thresholdsSaved";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Recompute()
    {
        var changed = await _scoring.RecomputeAllAsync(HttpContext.RequestAborted);
        TempData["Success"] = "leads.insights.rules.recomputed|" + changed.ToString(CultureInfo.InvariantCulture);
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ create / edit

    [HttpGet]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Create()
    {
        var rules = await _scoring.GetRulesAsync(HttpContext.RequestAborted);
        var next = rules.Count == 0 ? 10 : rules.Max(r => r.SortOrder) + 10;
        return View("Edit", await BuildEditAsync(new LeadScoreRuleForm { SortOrder = next }));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public Task<IActionResult> Create(LeadScoreRuleForm form) => SaveAsync(form, 0);

    [HttpGet]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Edit(int id)
    {
        var rule = await _scoring.GetRuleAsync(id, HttpContext.RequestAborted);
        if (rule == null) return NotFound();
        var form = new LeadScoreRuleForm
        {
            Id = rule.Id,
            NameEn = rule.NameEn,
            NameBn = rule.NameBn,
            Condition = rule.Condition,
            Points = rule.Points,
            MaxApplications = rule.MaxApplications,
            SortOrder = rule.SortOrder,
            IsActive = rule.IsActive
        };
        switch (rule.Condition)
        {
            case LeadScoreCondition.SourceIs: form.ParamSource = rule.Param; break;
            case LeadScoreCondition.InterestTypeIs: form.ParamInterest = rule.Param; break;
            case LeadScoreCondition.TimelineIs: form.ParamTimeline = rule.Param; break;
            case LeadScoreCondition.BudgetAtLeast: form.ParamBudget = rule.Param; break;
            case LeadScoreCondition.MessageContains: form.ParamKeywords = rule.Param; break;
            case LeadScoreCondition.StageIs: form.ParamStage = rule.Param; break;
            case LeadScoreCondition.TagIs: form.ParamTag = rule.Param; break;
        }
        return View(await BuildEditAsync(form));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public Task<IActionResult> Edit(int id, LeadScoreRuleForm form) => SaveAsync(form, id);

    private async Task<IActionResult> SaveAsync(LeadScoreRuleForm form, int id)
    {
        form.Id = id;
        var ct = HttpContext.RequestAborted;
        if (!ModelState.IsValid || !Enum.IsDefined(form.Condition))
            return View("Edit", await BuildEditAsync(form, "shared.error.validation"));

        var rule = new LeadScoreRule
        {
            Id = id,
            NameEn = form.NameEn,
            NameBn = form.NameBn,
            Condition = form.Condition,
            Param = form.ParamFor(form.Condition),
            Points = form.Points,
            MaxApplications = form.MaxApplications,
            SortOrder = form.SortOrder,
            IsActive = form.IsActive
        };
        var result = await _scoring.SaveRuleAsync(rule, this.CurrentUserId(), ct);
        if (!result.Success)
            return View("Edit", await BuildEditAsync(form, result.ErrorKey));

        TempData["Success"] = "leads.insights.rules.saved";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await _scoring.DeleteRuleAsync(id, this.CurrentUserId(), HttpContext.RequestAborted);
        if (result.Success) TempData["Success"] = "leads.insights.rules.deleted";
        else TempData["Error"] = result.ErrorKey;
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ helpers

    private async Task<LeadScoreRuleEditModel> BuildEditAsync(LeadScoreRuleForm form, string? errorKey = null)
    {
        if (errorKey != null) ModelState.AddModelError(string.Empty, _l[errorKey]);
        return new LeadScoreRuleEditModel { Form = form, Options = await LoadOptionsAsync(HttpContext.RequestAborted) };
    }

    private async Task<LeadScoreRuleOptions> LoadOptionsAsync(CancellationToken ct)
    {
        var sources = await _lookup.GetSourcesAsync(false, ct);
        var stages = await _lookup.GetStagesAsync(false, ct);
        var tags = await _lookup.GetTagsAsync(false, ct);
        return new LeadScoreRuleOptions
        {
            Sources = sources.Select(s => new LeadFilterOption(s.Code, s.NameEn, s.NameBn)).ToList(),
            Stages = stages.Select(s => new LeadFilterOption(s.Code, s.NameEn, s.NameBn)).ToList(),
            Tags = tags.Select(t => new LeadFilterOption(t.Id.ToString(CultureInfo.InvariantCulture), t.NameEn, t.NameBn)).ToList()
        };
    }

    /// <summary>Human readable parameter of a rule (names instead of codes). Null when the rule has no parameter.</summary>
    private (string? En, string? Bn) ParamLabel(LeadScoreRule rule, LeadScoreRuleOptions options)
    {
        var p = rule.Param;
        if (string.IsNullOrEmpty(p)) return (null, null);
        LeadFilterOption? Find(IEnumerable<LeadFilterOption> list) =>
            list.FirstOrDefault(o => string.Equals(o.Key, p, StringComparison.OrdinalIgnoreCase));

        switch (rule.Condition)
        {
            case LeadScoreCondition.SourceIs:
                { var o = Find(options.Sources); return o == null ? (p, null) : (o.NameEn, o.NameBn); }
            case LeadScoreCondition.StageIs:
                { var o = Find(options.Stages); return o == null ? (p, null) : (o.NameEn, o.NameBn); }
            case LeadScoreCondition.TagIs:
                { var o = Find(options.Tags); return o == null ? (p, null) : (o.NameEn, o.NameBn); }
            case LeadScoreCondition.InterestTypeIs:
                return Enum.TryParse<LeadInterestType>(p, true, out var i) ? (_l.GetIn("en", "leads.interest." + Camel(i)), _l.GetIn("bn", "leads.interest." + Camel(i))) : (p, null);
            case LeadScoreCondition.TimelineIs:
                return Enum.TryParse<LeadTimeline>(p, true, out var t) ? (_l.GetIn("en", "leads.timeline." + Camel(t)), _l.GetIn("bn", "leads.timeline." + Camel(t))) : (p, null);
            default:
                return (p, null);
        }
    }

    private static string Camel<T>(T value) where T : struct, Enum
    {
        var s = value.ToString();
        return s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
    }
}
