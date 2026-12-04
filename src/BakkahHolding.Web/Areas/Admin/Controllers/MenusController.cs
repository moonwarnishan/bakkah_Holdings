using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.SettingsCms;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Header and footer menu management: bilingual labels, visibility, ordering. All actions need settings.menus.</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Settings.Menus)]
public class MenusController : Controller
{
    private readonly IMenuService _menus;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public MenusController(IMenuService menus, IAuditLogService audit, ILocalizer localizer)
    {
        _menus = menus;
        _audit = audit;
        _l = localizer;
    }

    public async Task<IActionResult> Index(MenuLocation location = MenuLocation.Header)
    {
        if (!Enum.IsDefined(location)) location = MenuLocation.Header;
        var items = await _menus.GetAllAsync(location, HttpContext.RequestAborted);
        return View(new MenuIndexViewModel { Location = location, Items = items });
    }

    public async Task<IActionResult> Create(MenuLocation location = MenuLocation.Header, int? parentId = null)
    {
        if (!Enum.IsDefined(location)) location = MenuLocation.Header;
        var form = new MenuItemFormModel { Location = location, ParentId = parentId, IsActive = true };
        return View("Edit", await BuildEditAsync(form));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MenuItemFormModel form) => await SaveAsync(form, isNew: true);

    public async Task<IActionResult> Edit(int id)
    {
        var item = await _menus.GetAsync(id, HttpContext.RequestAborted);
        if (item == null) return NotFound();
        var form = new MenuItemFormModel
        {
            Id = item.Id,
            Location = item.Location,
            ParentId = item.ParentId,
            LabelEn = item.LabelEn,
            LabelBn = item.LabelBn,
            Url = item.Url,
            RequiresAuth = item.RequiresAuth,
            PermissionKey = item.PermissionKey,
            OpenInNewTab = item.OpenInNewTab,
            IsActive = item.IsActive
        };
        return View(await BuildEditAsync(form));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, MenuItemFormModel form)
    {
        form.Id = id;
        return await SaveAsync(form, isNew: false);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var item = await _menus.GetAsync(id, HttpContext.RequestAborted);
        if (item == null) return NotFound();

        await _menus.DeleteAsync(id, User.Identity?.Name, HttpContext.RequestAborted);
        await _audit.LogAsync(AuditActions.Deleted, nameof(MenuItem), id.ToString(),
            $"Menu item '{item.LabelEn}' ({item.Location}) deleted");
        TempData["Success"] = _l["settings.menus.deleted"];
        return RedirectToAction(nameof(Index), new { location = item.Location });
    }

    /// <summary>Flip the visibility of an item without opening the edit form.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(int id)
    {
        var item = await _menus.GetAsync(id, HttpContext.RequestAborted);
        if (item == null) return NotFound();

        item.IsActive = !item.IsActive;
        await _menus.SaveAsync(item, HttpContext.RequestAborted);
        await _audit.LogAsync(AuditActions.Updated, nameof(MenuItem), id.ToString(),
            $"Menu item '{item.LabelEn}' ({item.Location}) {(item.IsActive ? "shown" : "hidden")}");
        TempData["Success"] = _l["settings.saved"];
        return RedirectToAction(nameof(Index), new { location = item.Location });
    }

    /// <summary>Move one item up or down among its siblings (no JavaScript needed).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Move(int id, string direction)
    {
        var ct = HttpContext.RequestAborted;
        var item = await _menus.GetAsync(id, ct);
        if (item == null) return NotFound();

        var siblings = (await _menus.GetAllAsync(item.Location, ct))
            .Where(m => m.ParentId == item.ParentId)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Id)
            .Select(m => m.Id)
            .ToList();
        var index = siblings.IndexOf(id);
        var target = string.Equals(direction, "up", StringComparison.OrdinalIgnoreCase) ? index - 1 : index + 1;
        if (index >= 0 && target >= 0 && target < siblings.Count)
        {
            (siblings[index], siblings[target]) = (siblings[target], siblings[index]);
            await _menus.ReorderAsync(item.Location, item.ParentId, siblings, ct);
            await _audit.LogAsync(AuditActions.Updated, nameof(MenuItem), id.ToString(),
                $"Menu item '{item.LabelEn}' ({item.Location}) moved {direction}");
        }
        return RedirectToAction(nameof(Index), new { location = item.Location });
    }

    /// <summary>Drag-and-drop persistence: the complete id order of one sibling group.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reorder(MenuLocation location, int? parentId, string orderedIds)
    {
        if (!Enum.IsDefined(location)) return BadRequest();
        var ids = new List<int>();
        foreach (var part in (orderedIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out var id)) return BadRequest();
            ids.Add(id);
        }
        if (ids.Count == 0 || ids.Count > 200) return BadRequest();

        await _menus.ReorderAsync(location, parentId, ids, HttpContext.RequestAborted);
        await _audit.LogAsync(AuditActions.Updated, nameof(MenuItem), parentId?.ToString(),
            $"{location} menu reordered ({ids.Count} items)");
        return Ok();
    }

    // ---------------------------------------------------------------------------------------------

    private async Task<IActionResult> SaveAsync(MenuItemFormModel form, bool isNew)
    {
        if (!Enum.IsDefined(form.Location)) form.Location = MenuLocation.Header;

        if (ModelState.IsValid)
        {
            try
            {
                var saved = await _menus.SaveAsync(new MenuItem
                {
                    Id = form.Id,
                    Location = form.Location,
                    ParentId = form.ParentId,
                    LabelEn = form.LabelEn ?? string.Empty,
                    LabelBn = form.LabelBn,
                    Url = form.Url,
                    RequiresAuth = form.RequiresAuth,
                    PermissionKey = form.PermissionKey,
                    OpenInNewTab = form.OpenInNewTab,
                    IsActive = form.IsActive
                }, HttpContext.RequestAborted);

                await _audit.LogAsync(isNew ? AuditActions.Created : AuditActions.Updated, nameof(MenuItem), saved.Id.ToString(),
                    $"Menu item '{saved.LabelEn}' ({saved.Location}) {(isNew ? "created" : "updated")}");
                TempData["Success"] = _l["settings.saved"];
                return RedirectToAction(nameof(Index), new { location = saved.Location });
            }
            catch (ArgumentException ex)
            {
                var field = ex.ParamName ?? string.Empty;
                // The service message is a localizer key; show a generic message for anything unexpected.
                var message = _l.Exists(ex.Message) ? _l[ex.Message] : _l["settings.menus.err.generic"];
                ModelState.AddModelError(field, message);
            }
        }

        return View("Edit", await BuildEditAsync(form));
    }

    private async Task<MenuEditViewModel> BuildEditAsync(MenuItemFormModel form)
    {
        var all = await _menus.GetAllAsync(form.Location, HttpContext.RequestAborted);
        return new MenuEditViewModel
        {
            Form = form,
            ParentOptions = all.Where(m => m.ParentId == null && m.Id != form.Id).OrderBy(m => m.SortOrder).ToList()
        };
    }
}
