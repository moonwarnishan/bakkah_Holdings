using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Posted shape of the team group form (no mass assignment of entity internals).</summary>
public class TeamGroupForm
{
    public int Id { get; set; }
    public string? Slug { get; set; }
    public string? NameEn { get; set; }
    public string? NameBn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

[Area(AppConstants.Areas.Admin)]
public class TeamGroupsController : Controller
{
    private readonly ITeamService _team;
    private readonly ILocalizer _l;
    private readonly IAuditLogService _audit;

    public TeamGroupsController(ITeamService team, ILocalizer localizer, IAuditLogService audit)
    {
        _team = team;
        _l = localizer;
        _audit = audit;
    }

    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var groups = await _team.GetGroupsAsync(ct);
        var members = await _team.GetMembersAsync(null, ct);
        ViewBag.MemberCounts = members.GroupBy(m => m.TeamGroupId).ToDictionary(g => g.Key, g => g.Count());
        return View(groups);
    }

    [HasPermission(Permissions.Team.Manage)]
    public IActionResult Create() => View("Form", new TeamGroupForm { SortOrder = 0, IsActive = true });

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Create(TeamGroupForm model, CancellationToken ct)
    {
        model.Id = 0;
        Validate(model);
        if (!ModelState.IsValid) return View("Form", model);

        var saved = await _team.SaveGroupAsync(ToEntity(model), ct);
        await _audit.LogAsync("Create", nameof(TeamGroup), saved.Id.ToString(), $"Team group '{saved.NameEn}' created");
        TempData["Success"] = _l["team.admin.groups.created"];
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var g = await _team.GetGroupAsync(id, ct);
        if (g == null) return NotFound();
        return View("Form", new TeamGroupForm
        {
            Id = g.Id, Slug = g.Slug, NameEn = g.NameEn, NameBn = g.NameBn, SortOrder = g.SortOrder, IsActive = g.IsActive
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Edit(int id, TeamGroupForm model, CancellationToken ct)
    {
        model.Id = id;
        if (await _team.GetGroupAsync(id, ct) == null) return NotFound();
        Validate(model);
        if (!ModelState.IsValid) return View("Form", model);

        var saved = await _team.SaveGroupAsync(ToEntity(model), ct);
        await _audit.LogAsync("Update", nameof(TeamGroup), saved.Id.ToString(), $"Team group '{saved.NameEn}' updated");
        TempData["Success"] = _l["team.admin.groups.updated"];
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var g = await _team.GetGroupAsync(id, ct);
        if (g == null) return NotFound();

        if (await _team.DeleteGroupAsync(id, User.Identity?.Name, ct))
        {
            await _audit.LogAsync("Delete", nameof(TeamGroup), id.ToString(), $"Team group '{g.NameEn}' deleted");
            TempData["Success"] = _l["team.admin.groups.deleted"];
        }
        else
        {
            TempData["Error"] = _l["team.admin.groups.deleteBlocked"];
        }
        return RedirectToAction(nameof(Index));
    }

    private void Validate(TeamGroupForm m)
    {
        if (string.IsNullOrWhiteSpace(m.NameEn))
            ModelState.AddModelError(nameof(m.NameEn), _l["team.admin.validation.nameRequired"]);
        if ((m.NameEn?.Length ?? 0) > 200) ModelState.AddModelError(nameof(m.NameEn), _l["team.admin.validation.tooLong"]);
        if ((m.NameBn?.Length ?? 0) > 200) ModelState.AddModelError(nameof(m.NameBn), _l["team.admin.validation.tooLong"]);
        if ((m.Slug?.Length ?? 0) > 100) ModelState.AddModelError(nameof(m.Slug), _l["team.admin.validation.tooLong"]);
        if (m.SortOrder < 0 || m.SortOrder > 100000)
            ModelState.AddModelError(nameof(m.SortOrder), _l["team.admin.validation.orderRange"]);
    }

    private static TeamGroup ToEntity(TeamGroupForm m) => new()
    {
        Id = m.Id,
        Slug = m.Slug?.Trim() ?? string.Empty,
        NameEn = m.NameEn?.Trim() ?? string.Empty,
        NameBn = m.NameBn,
        SortOrder = m.SortOrder,
        IsActive = m.IsActive
    };
}
