using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

public class LeadTeamForm
{
    public int Id { get; set; }
    public string? NameEn { get; set; }
    public string? NameBn { get; set; }
    public string? ManagerUserId { get; set; }
    public bool IsActive { get; set; } = true;
    public List<string> MemberUserIds { get; set; } = new();
}

public sealed record LeadTeamRow(int Id, string Name, string Manager, int MemberCount, bool IsActive);

public sealed class LeadTeamFormVm
{
    public LeadTeamForm Form { get; set; } = new();
    /// <summary>Assignable staff plus the team's current people (so nobody silently drops out on save).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> People { get; set; } = Array.Empty<KeyValuePair<string, string>>();
}

/// <summary>Sales teams: drive the "team" visibility scope and team round-robin (permission leads.settings).</summary>
[Area(AppConstants.Areas.Admin)]
public class LeadTeamsController : Controller
{
    private readonly ILeadAssignmentService _assignment;
    private readonly ILeadCommLookupService _pick;
    private readonly ILocalizer _l;

    public LeadTeamsController(ILeadAssignmentService assignment, ILeadCommLookupService pick, ILocalizer localizer)
    {
        _assignment = assignment;
        _pick = pick;
        _l = localizer;
    }

    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var teams = await _assignment.GetTeamsAsync(ct);
        var names = await _pick.GetUserNamesAsync(teams.Where(t => t.ManagerUserId != null).Select(t => t.ManagerUserId!), ct);
        var rows = teams.Select(t => new LeadTeamRow(t.Id, t.Name(_l.Language),
            t.ManagerUserId != null ? names.GetValueOrDefault(t.ManagerUserId) ?? "-" : "-", t.Members.Count, t.IsActive)).ToList();
        return View(rows);
    }

    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Create(CancellationToken ct) => View("Form", await BuildVmAsync(new LeadTeamForm(), ct));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Create(LeadTeamForm model, CancellationToken ct)
    {
        model.Id = 0;
        return await SaveAsync(model, ct);
    }

    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var t = await _assignment.GetTeamAsync(id, ct);
        if (t == null) return NotFound();
        return View("Form", await BuildVmAsync(new LeadTeamForm
        {
            Id = t.Id, NameEn = t.NameEn, NameBn = t.NameBn, ManagerUserId = t.ManagerUserId, IsActive = t.IsActive,
            MemberUserIds = t.Members.Select(m => m.UserId).ToList()
        }, ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Edit(int id, LeadTeamForm model, CancellationToken ct)
    {
        if (await _assignment.GetTeamAsync(id, ct) == null) return NotFound();
        model.Id = id;
        return await SaveAsync(model, ct);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var result = await _assignment.DeleteTeamAsync(id, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.comm.team.deleted";
        else TempData["Error"] = result.ErrorKey ?? "leads.comm.err.teamNotFound";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(LeadTeamForm model, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model.NameEn))
            ModelState.AddModelError(nameof(model.NameEn), _l["leads.comm.err.teamNameRequired"]);
        if ((model.NameEn?.Length ?? 0) > 100) ModelState.AddModelError(nameof(model.NameEn), _l["leads.comm.err.tooLong"]);
        if ((model.NameBn?.Length ?? 0) > 100) ModelState.AddModelError(nameof(model.NameBn), _l["leads.comm.err.tooLong"]);

        if (ModelState.IsValid)
        {
            var team = new LeadTeam
            {
                Id = model.Id, NameEn = model.NameEn!.Trim(), NameBn = model.NameBn, ManagerUserId = model.ManagerUserId, IsActive = model.IsActive
            };
            var result = await _assignment.SaveTeamAsync(team, model.MemberUserIds, this.CurrentUserId(), ct);
            if (result.Success)
            {
                TempData["Success"] = "leads.comm.team.saved";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, _l[result.ErrorKey ?? "leads.comm.err.teamNameRequired"]);
        }
        return View("Form", await BuildVmAsync(model, ct));
    }

    private async Task<LeadTeamFormVm> BuildVmAsync(LeadTeamForm form, CancellationToken ct)
    {
        var people = (await _assignment.GetAssignableUsersAsync(ct)).ToDictionary(u => u.UserId, u => u.DisplayName);
        var extra = form.MemberUserIds.Concat(form.ManagerUserId != null ? new[] { form.ManagerUserId } : Array.Empty<string>())
            .Where(u => !people.ContainsKey(u)).ToList();
        if (extra.Count > 0)
            foreach (var kv in await _pick.GetUserNamesAsync(extra, ct)) people[kv.Key] = kv.Value;

        return new LeadTeamFormVm
        {
            Form = form,
            People = people.OrderBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase).ToList()
        };
    }
}
