using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Posted shape of the assignment rule form (no mass assignment of entity internals such as the round-robin cursor).</summary>
public class LeadRuleForm
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public int Priority { get; set; } = 100;
    public bool IsActive { get; set; } = true;
    public int? MatchSourceId { get; set; }
    public int? MatchPropertyId { get; set; }
    public int? MatchProjectId { get; set; }
    public int? MatchServiceItemId { get; set; }
    public LeadInterestType? MatchInterestType { get; set; }
    public string? MatchAreaContains { get; set; }
    public LeadAssignmentStrategy Strategy { get; set; } = LeadAssignmentStrategy.SpecificUser;
    public string? AssignToUserId { get; set; }
    public int? TeamId { get; set; }
    public List<string> PoolUserIds { get; set; } = new();
}

public sealed record LeadRuleRow(int Id, string Name, int Priority, bool IsActive, bool IsCatchAll, IReadOnlyList<string> Matches, string StrategyLabel, string Target);

public sealed class LeadRuleFormVm
{
    public LeadRuleForm Form { get; set; } = new();
    public IReadOnlyList<LeadSource> Sources { get; set; } = Array.Empty<LeadSource>();
    public IReadOnlyList<LeadPickOption> Projects { get; set; } = Array.Empty<LeadPickOption>();
    public IReadOnlyList<LeadPickOption> Services { get; set; } = Array.Empty<LeadPickOption>();
    public IReadOnlyList<LeadAssignableUser> Users { get; set; } = Array.Empty<LeadAssignableUser>();
    public IReadOnlyList<LeadTeam> Teams { get; set; } = Array.Empty<LeadTeam>();
    public string? PropertyTitle { get; set; }
}

public sealed class LeadAssignmentSettingsForm
{
    public bool RoundRobinEnabled { get; set; }
    public bool AutoAssignOnCreate { get; set; }
}

/// <summary>Admin screens for rule based assignment and the round-robin switches (permission leads.settings).</summary>
[Area(AppConstants.Areas.Admin)]
public class LeadAssignmentRulesController : Controller
{
    private readonly ILeadAssignmentService _assignment;
    private readonly ILeadLookupService _lookup;
    private readonly ILeadCommLookupService _pick;
    private readonly ILeadSettingsService _settings;
    private readonly ILocalizer _l;

    public LeadAssignmentRulesController(ILeadAssignmentService assignment, ILeadLookupService lookup, ILeadCommLookupService pick,
        ILeadSettingsService settings, ILocalizer localizer)
    {
        _assignment = assignment;
        _lookup = lookup;
        _pick = pick;
        _settings = settings;
        _l = localizer;
    }

    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var rules = await _assignment.GetRulesAsync(ct);
        var sources = (await _lookup.GetSourcesAsync(true, ct)).ToDictionary(s => s.Id, s => s.Name(_l.Language));
        var projects = (await _pick.GetProjectOptionsAsync(ct)).ToDictionary(p => p.Id, p => Pick(p));
        var services = (await _pick.GetServiceOptionsAsync(ct)).ToDictionary(p => p.Id, p => Pick(p));
        var properties = await _pick.GetPropertyTitlesAsync(rules.Where(r => r.MatchPropertyId.HasValue).Select(r => r.MatchPropertyId!.Value), ct);

        var userIds = rules.Select(r => r.AssignToUserId).Concat(rules.SelectMany(r => r.Pool.Select(p => (string?)p.UserId)))
            .Where(u => u != null).Select(u => u!);
        var users = await _pick.GetUserNamesAsync(userIds, ct);

        var rows = new List<LeadRuleRow>();
        foreach (var r in rules)
        {
            var matches = new List<string>();
            if (r.MatchSourceId.HasValue) matches.Add($"{_l["leads.comm.rule.source"]}: {sources.GetValueOrDefault(r.MatchSourceId.Value) ?? "#" + r.MatchSourceId}");
            if (r.MatchPropertyId.HasValue) matches.Add($"{_l["leads.comm.rule.property"]}: {properties.GetValueOrDefault(r.MatchPropertyId.Value) ?? "#" + r.MatchPropertyId}");
            if (r.MatchProjectId.HasValue) matches.Add($"{_l["leads.comm.rule.project"]}: {projects.GetValueOrDefault(r.MatchProjectId.Value) ?? "#" + r.MatchProjectId}");
            if (r.MatchServiceItemId.HasValue) matches.Add($"{_l["leads.comm.rule.service"]}: {services.GetValueOrDefault(r.MatchServiceItemId.Value) ?? "#" + r.MatchServiceItemId}");
            if (r.MatchInterestType.HasValue) matches.Add($"{_l["leads.comm.rule.interest"]}: {_l["leads.interest." + Camel(r.MatchInterestType.Value.ToString())]}");
            if (!string.IsNullOrWhiteSpace(r.MatchAreaContains)) matches.Add($"{_l["leads.comm.rule.area"]}: {r.MatchAreaContains}");

            var target = r.Strategy switch
            {
                LeadAssignmentStrategy.SpecificUser => r.AssignToUserId == null ? "-" : users.GetValueOrDefault(r.AssignToUserId) ?? "-",
                LeadAssignmentStrategy.RoundRobinPool => string.Join(", ", r.Pool.OrderBy(p => p.SortOrder).Select(p => users.GetValueOrDefault(p.UserId) ?? "-")),
                LeadAssignmentStrategy.RoundRobinTeam => r.Team == null ? "-" : r.Team.Name(_l.Language),
                _ => "-"
            };

            rows.Add(new LeadRuleRow(r.Id, r.Name, r.Priority, r.IsActive, matches.Count == 0, matches,
                _l["leads.comm.strategy." + Camel(r.Strategy.ToString())], target));
        }

        var settings = await _settings.GetAsync(ct);
        ViewBag.RoundRobinEnabled = settings.RoundRobinEnabled;
        ViewBag.AutoAssignOnCreate = settings.AutoAssignOnCreate;
        return View(rows);
    }

    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Create(CancellationToken ct) =>
        View("Form", await BuildVmAsync(new LeadRuleForm(), ct));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Create(LeadRuleForm model, CancellationToken ct)
    {
        model.Id = 0;
        return await SaveAsync(model, ct);
    }

    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var r = await _assignment.GetRuleAsync(id, ct);
        if (r == null) return NotFound();
        var form = new LeadRuleForm
        {
            Id = r.Id, Name = r.Name, Priority = r.Priority, IsActive = r.IsActive,
            MatchSourceId = r.MatchSourceId, MatchPropertyId = r.MatchPropertyId, MatchProjectId = r.MatchProjectId,
            MatchServiceItemId = r.MatchServiceItemId, MatchInterestType = r.MatchInterestType, MatchAreaContains = r.MatchAreaContains,
            Strategy = r.Strategy, AssignToUserId = r.AssignToUserId, TeamId = r.TeamId,
            PoolUserIds = r.Pool.OrderBy(p => p.SortOrder).Select(p => p.UserId).ToList()
        };
        return View("Form", await BuildVmAsync(form, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Edit(int id, LeadRuleForm model, CancellationToken ct)
    {
        if (await _assignment.GetRuleAsync(id, ct) == null) return NotFound();
        model.Id = id;
        return await SaveAsync(model, ct);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var result = await _assignment.DeleteRuleAsync(id, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.comm.rule.deleted";
        else TempData["Error"] = result.ErrorKey ?? "leads.comm.err.ruleNotFound";
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Settings(CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        return View(new LeadAssignmentSettingsForm { RoundRobinEnabled = s.RoundRobinEnabled, AutoAssignOnCreate = s.AutoAssignOnCreate });
    }

    /// <summary>Saves only the two assignment switches; every other lead setting keeps its value.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Settings(LeadAssignmentSettingsForm model, CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        // The cached snapshot is shared: work on a copy so a failed save cannot leak half-edited values.
        var copy = System.Text.Json.JsonSerializer.Deserialize<LeadSettingsModel>(System.Text.Json.JsonSerializer.Serialize(s)) ?? s;
        copy.RoundRobinEnabled = model.RoundRobinEnabled;
        copy.AutoAssignOnCreate = model.AutoAssignOnCreate;
        await _settings.SaveAsync(copy, this.CurrentUserId(), ct);
        TempData["Success"] = "leads.comm.settings.saved";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(LeadRuleForm model, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model.Name))
            ModelState.AddModelError(nameof(model.Name), _l["leads.comm.err.ruleNameRequired"]);
        if ((model.Name?.Length ?? 0) > 150)
            ModelState.AddModelError(nameof(model.Name), _l["leads.comm.err.tooLong"]);
        if ((model.MatchAreaContains?.Length ?? 0) > 200)
            ModelState.AddModelError(nameof(model.MatchAreaContains), _l["leads.comm.err.tooLong"]);

        if (ModelState.IsValid)
        {
            var rule = new LeadAssignmentRule
            {
                Id = model.Id, Name = model.Name!.Trim(), Priority = model.Priority, IsActive = model.IsActive,
                MatchSourceId = model.MatchSourceId, MatchPropertyId = model.MatchPropertyId, MatchProjectId = model.MatchProjectId,
                MatchServiceItemId = model.MatchServiceItemId, MatchInterestType = model.MatchInterestType,
                MatchAreaContains = model.MatchAreaContains, Strategy = model.Strategy,
                AssignToUserId = model.AssignToUserId, TeamId = model.TeamId
            };
            var result = await _assignment.SaveRuleAsync(rule, model.PoolUserIds, this.CurrentUserId(), ct);
            if (result.Success)
            {
                TempData["Success"] = "leads.comm.rule.saved";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, _l[result.ErrorKey ?? "leads.comm.err.ruleNameRequired"]);
        }
        return View("Form", await BuildVmAsync(model, ct));
    }

    private async Task<LeadRuleFormVm> BuildVmAsync(LeadRuleForm form, CancellationToken ct)
    {
        string? propertyTitle = null;
        if (form.MatchPropertyId.HasValue)
            propertyTitle = (await _pick.GetPropertyTitlesAsync(new[] { form.MatchPropertyId.Value }, ct)).GetValueOrDefault(form.MatchPropertyId.Value);

        return new LeadRuleFormVm
        {
            Form = form,
            Sources = await _lookup.GetSourcesAsync(false, ct),
            Projects = await _pick.GetProjectOptionsAsync(ct),
            Services = await _pick.GetServiceOptionsAsync(ct),
            Users = await _assignment.GetAssignableUsersAsync(ct),
            Teams = (await _assignment.GetTeamsAsync(ct)).Where(t => t.IsActive).ToList(),
            PropertyTitle = propertyTitle
        };
    }

    private string Pick(LeadPickOption o) => _l.IsBangla && !string.IsNullOrWhiteSpace(o.NameBn) ? o.NameBn! : o.NameEn;

    private static string Camel(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
