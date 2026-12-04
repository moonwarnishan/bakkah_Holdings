using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Posted shape of the team member form (no mass assignment of entity internals).</summary>
public class TeamMemberForm
{
    public int Id { get; set; }
    public string? Slug { get; set; }
    public string? NameEn { get; set; }
    public string? NameBn { get; set; }
    public string? RoleEn { get; set; }
    public string? RoleBn { get; set; }
    public int TeamGroupId { get; set; }
    public int SortOrder { get; set; }
    public string? Photo { get; set; }
    public bool RemovePhoto { get; set; }
    public string? BioParagraphsEn { get; set; }
    public string? BioParagraphsBn { get; set; }
    public string? BioBulletsEn { get; set; }
    public string? BioBulletsBn { get; set; }
    public string? LinkedIn { get; set; }
    public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
}

[Area(AppConstants.Areas.Admin)]
public class TeamMembersController : Controller
{
    private const long MaxPhotoBytes = 5 * 1024 * 1024;

    private readonly ITeamService _team;
    private readonly IImageService _images;
    private readonly ILocalizer _l;
    private readonly IAuditLogService _audit;

    public TeamMembersController(ITeamService team, IImageService images, ILocalizer localizer, IAuditLogService audit)
    {
        _team = team;
        _images = images;
        _l = localizer;
        _audit = audit;
    }

    [HasPermission(Permissions.Team.View, Permissions.Team.Manage)]
    public async Task<IActionResult> Index(int? groupId, CancellationToken ct)
    {
        ViewBag.Groups = await _team.GetGroupsAsync(ct);
        ViewBag.GroupId = groupId;
        var members = await _team.GetMembersAsync(groupId, ct);
        return View(members);
    }

    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Create(int? groupId, CancellationToken ct)
    {
        var form = new TeamMemberForm { TeamGroupId = groupId ?? 0, IsActive = true };
        await FillGroupsAsync(form.TeamGroupId, ct);
        return View("Form", form);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Create(TeamMemberForm model, IFormFile? photoFile, CancellationToken ct)
    {
        model.Id = 0;
        model.Photo = null;
        await ValidateAsync(model, photoFile, ct);
        if (ModelState.IsValid) await ApplyPhotoAsync(model, photoFile, null);
        if (!ModelState.IsValid)
        {
            await FillGroupsAsync(model.TeamGroupId, ct);
            return View("Form", model);
        }

        var saved = await _team.SaveMemberAsync(ToEntity(model), ct);
        await _audit.LogAsync("Create", nameof(TeamMember), saved.Id.ToString(), $"Team member '{saved.NameEn}' created");
        TempData["Success"] = _l["team.admin.members.created"];
        return RedirectToAction(nameof(Index), new { groupId = saved.TeamGroupId });
    }

    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var m = await _team.GetMemberAsync(id, ct);
        if (m == null) return NotFound();
        var form = new TeamMemberForm
        {
            Id = m.Id, Slug = m.Slug, NameEn = m.NameEn, NameBn = m.NameBn, RoleEn = m.RoleEn, RoleBn = m.RoleBn,
            TeamGroupId = m.TeamGroupId, SortOrder = m.SortOrder, Photo = m.Photo,
            BioParagraphsEn = m.BioParagraphsEn, BioParagraphsBn = m.BioParagraphsBn,
            BioBulletsEn = m.BioBulletsEn, BioBulletsBn = m.BioBulletsBn,
            LinkedIn = m.LinkedIn, Email = m.Email, IsActive = m.IsActive
        };
        await FillGroupsAsync(form.TeamGroupId, ct);
        return View("Form", form);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Edit(int id, TeamMemberForm model, IFormFile? photoFile, CancellationToken ct)
    {
        var existing = await _team.GetMemberAsync(id, ct);
        if (existing == null) return NotFound();

        model.Id = id;
        model.Photo = existing.Photo; // never trust a posted photo path
        await ValidateAsync(model, photoFile, ct);
        string? oldPhoto = null;
        if (ModelState.IsValid) oldPhoto = await ApplyPhotoAsync(model, photoFile, existing.Photo);
        if (!ModelState.IsValid)
        {
            await FillGroupsAsync(model.TeamGroupId, ct);
            return View("Form", model);
        }

        var saved = await _team.SaveMemberAsync(ToEntity(model), ct);
        if (!string.IsNullOrEmpty(oldPhoto)) await _images.DeleteImageAsync(oldPhoto);
        await _audit.LogAsync("Update", nameof(TeamMember), saved.Id.ToString(), $"Team member '{saved.NameEn}' updated");
        TempData["Success"] = _l["team.admin.members.updated"];
        return RedirectToAction(nameof(Index), new { groupId = saved.TeamGroupId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var m = await _team.GetMemberAsync(id, ct);
        if (m == null) return NotFound();
        await _team.DeleteMemberAsync(id, User.Identity?.Name, ct);
        await _audit.LogAsync("Delete", nameof(TeamMember), id.ToString(), $"Team member '{m.NameEn}' deleted");
        TempData["Success"] = _l["team.admin.members.deleted"];
        return RedirectToAction(nameof(Index), new { groupId = m.TeamGroupId });
    }

    /// <summary>Shows or hides a member on the public page.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> ToggleActive(int id, CancellationToken ct)
    {
        var m = await _team.GetMemberAsync(id, ct);
        if (m == null) return NotFound();
        m.IsActive = !m.IsActive;
        await _team.SaveMemberAsync(m, ct);
        await _audit.LogAsync("Update", nameof(TeamMember), id.ToString(),
            $"Team member '{m.NameEn}' {(m.IsActive ? "shown" : "hidden")}");
        TempData["Success"] = _l["team.admin.members.toggled"];
        return RedirectToAction(nameof(Index), new { groupId = m.TeamGroupId });
    }

    /// <summary>
    /// Reorders inside a group. Either moves one member (<paramref name="id"/> + direction up/down)
    /// or applies a full order from <paramref name="ids"/> (for drag and drop clients).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Team.Manage)]
    public async Task<IActionResult> Reorder(int groupId, int? id, string? direction, int[]? ids, CancellationToken ct)
    {
        if (await _team.GetGroupAsync(groupId, ct) == null) return NotFound();

        var members = (await _team.GetMembersAsync(groupId, ct)).Select(m => m.Id).ToList();
        List<int> order;
        if (ids is { Length: > 0 })
        {
            order = ids.Where(members.Contains).Distinct().ToList();
            order.AddRange(members.Where(x => !order.Contains(x)));
        }
        else if (id.HasValue && members.Contains(id.Value) && (direction == "up" || direction == "down"))
        {
            order = members;
            var i = order.IndexOf(id.Value);
            var j = direction == "up" ? i - 1 : i + 1;
            if (j >= 0 && j < order.Count) (order[i], order[j]) = (order[j], order[i]);
        }
        else
        {
            return BadRequest();
        }

        await _team.ReorderMembersAsync(groupId, order, ct);
        await _audit.LogAsync("Update", nameof(TeamMember), groupId.ToString(), "Team members reordered");
        TempData["Success"] = _l["team.admin.members.moved"];
        return RedirectToAction(nameof(Index), new { groupId });
    }

    // ------------------------------------------------------------------ helpers

    private async Task FillGroupsAsync(int selected, CancellationToken ct)
    {
        var groups = await _team.GetGroupsAsync(ct);
        ViewBag.GroupItems = groups
            .Select(g => new SelectListItem(g.Name(_l.Language), g.Id.ToString(), g.Id == selected))
            .ToList();
    }

    private async Task ValidateAsync(TeamMemberForm m, IFormFile? photo, CancellationToken ct)
    {
        void Err(string field, string key) => ModelState.AddModelError(field, _l[key]);

        if (string.IsNullOrWhiteSpace(m.NameEn)) Err(nameof(m.NameEn), "team.admin.validation.nameRequired");
        if ((m.NameEn?.Length ?? 0) > 200) Err(nameof(m.NameEn), "team.admin.validation.tooLong");
        if ((m.NameBn?.Length ?? 0) > 200) Err(nameof(m.NameBn), "team.admin.validation.tooLong");
        if ((m.RoleEn?.Length ?? 0) > 200) Err(nameof(m.RoleEn), "team.admin.validation.tooLong");
        if ((m.RoleBn?.Length ?? 0) > 200) Err(nameof(m.RoleBn), "team.admin.validation.tooLong");
        if ((m.Slug?.Length ?? 0) > 150) Err(nameof(m.Slug), "team.admin.validation.tooLong");
        if (m.SortOrder < 0 || m.SortOrder > 100000) Err(nameof(m.SortOrder), "team.admin.validation.orderRange");

        if (m.TeamGroupId <= 0 || await _team.GetGroupAsync(m.TeamGroupId, ct) == null)
            Err(nameof(m.TeamGroupId), "team.admin.validation.groupRequired");

        if (!string.IsNullOrWhiteSpace(m.Email))
        {
            if (m.Email.Length > 200 || !new EmailAddressAttribute().IsValid(m.Email.Trim()))
                Err(nameof(m.Email), "team.admin.validation.emailInvalid");
        }

        if (!string.IsNullOrWhiteSpace(m.LinkedIn))
        {
            var ok = m.LinkedIn.Length <= 500
                     && Uri.TryCreate(m.LinkedIn.Trim(), UriKind.Absolute, out var u)
                     && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);
            if (!ok) Err(nameof(m.LinkedIn), "team.admin.validation.urlInvalid");
        }

        if (photo != null && photo.Length > MaxPhotoBytes)
            ModelState.AddModelError("photoFile", _l["team.admin.validation.tooLong"]);
    }

    /// <summary>
    /// Applies an uploaded photo or a removal request to the form. Returns the old image path
    /// that should be deleted after a successful save (or null).
    /// </summary>
    private async Task<string?> ApplyPhotoAsync(TeamMemberForm model, IFormFile? file, string? current)
    {
        if (file != null && file.Length > 0)
        {
            var result = await _images.UploadAndConvertToWebPAsync(file, "team",
                new ImageOptions { MaxWidth = 900, Quality = 85 });
            if (!result.Success || string.IsNullOrEmpty(result.ImagePath))
            {
                ModelState.AddModelError("photoFile", _l.Get("team.admin.members.photoFailed", result.ErrorMessage ?? ""));
                return null;
            }
            model.Photo = result.ImagePath;
            return current;
        }

        if (model.RemovePhoto && !string.IsNullOrEmpty(current))
        {
            model.Photo = null;
            return current;
        }
        return null;
    }

    private static TeamMember ToEntity(TeamMemberForm m) => new()
    {
        Id = m.Id,
        Slug = m.Slug?.Trim() ?? string.Empty,
        NameEn = m.NameEn?.Trim() ?? string.Empty,
        NameBn = m.NameBn,
        RoleEn = m.RoleEn,
        RoleBn = m.RoleBn,
        TeamGroupId = m.TeamGroupId,
        SortOrder = m.SortOrder,
        Photo = m.Photo,
        BioParagraphsEn = m.BioParagraphsEn,
        BioParagraphsBn = m.BioParagraphsBn,
        BioBulletsEn = m.BioBulletsEn,
        BioBulletsBn = m.BioBulletsBn,
        LinkedIn = m.LinkedIn,
        Email = m.Email,
        IsActive = m.IsActive
    };
}
