using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// Roles and the permission matrix (module M4). Viewing needs roles.view, every change needs roles.manage.
/// SuperAdmin is shown but can never be edited, renamed or deleted; other system roles keep their name but
/// their matrix is editable. A non-SuperAdmin can only grant permissions they hold themselves.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class RolesController : Controller
{
    private readonly IRolePermissionService _rolePermissions;
    private readonly IRoleAdministrationService _roleAdmin;
    private readonly ILocalizer _localizer;

    public RolesController(IRolePermissionService rolePermissions, IRoleAdministrationService roleAdmin, ILocalizer localizer)
    {
        _rolePermissions = rolePermissions;
        _roleAdmin = roleAdmin;
        _localizer = localizer;
    }

    [HasPermission(Permissions.Roles.View)]
    public async Task<IActionResult> Index()
    {
        var roles = await _rolePermissions.GetRolesAsync();
        var pending = await HttpContext.RequestServices.GetRequiredService<IPermissionCatalogReview>().GetPendingByRoleAsync();
        return View(new RoleIndexViewModel
        {
            Roles = roles.OrderByDescending(r => r.IsProtected).ThenByDescending(r => r.IsSystem).ThenBy(r => r.Name).ToList(),
            PendingNew = pending
        });
    }

    /// <summary>One-click review of the "new permissions available" badge for a custom role (G4).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Roles.Manage)]
    public async Task<IActionResult> MarkReviewed(string id)
    {
        var role = await _roleAdmin.GetRoleAsync(id);
        if (role == null)
        {
            TempData["Error"] = _localizer["roles.err.notFound"];
            return RedirectToAction(nameof(Index));
        }
        if (!role.IsProtected && !role.IsSystem)
        {
            await HttpContext.RequestServices.GetRequiredService<IPermissionCatalogReview>().MarkReviewedAsync(role.Name);
            TempData["Success"] = _localizer.Get("roles.newPerms.reviewedMsg", role.Name);
        }
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Roles.Manage)]
    public async Task<IActionResult> Create(string? copyFrom)
    {
        var model = new RoleEditViewModel { IsNew = true, CanManage = true };
        if (!string.IsNullOrWhiteSpace(copyFrom))
        {
            var source = await _roleAdmin.GetRoleAsync(copyFrom);
            if (source != null && !source.IsProtected)
            {
                model.Selected = source.Permissions.ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }
        await FillAllowedAsync(model);
        return View("Edit", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Roles.Manage)]
    public async Task<IActionResult> Create(string name, string[]? permissions)
    {
        var result = await _roleAdmin.CreateRoleAsync(User, name, permissions ?? Array.Empty<string>());
        if (!result.Success)
        {
            var model = new RoleEditViewModel
            {
                IsNew = true,
                CanManage = true,
                Name = name,
                Selected = (permissions ?? Array.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase)
            };
            await FillAllowedAsync(model);
            ModelState.AddModelError(nameof(RoleEditViewModel.Name), Msg(result.Error));
            return View("Edit", model);
        }

        TempData["Success"] = _localizer.Get("roles.msg.created", (name ?? "").Trim());
        return RedirectToAction(nameof(Edit), new { id = (name ?? "").Trim() });
    }

    // Read-only matrix for roles.view; the Save button and checkboxes are only enabled with roles.manage.
    [HasPermission(Permissions.Roles.View)]
    public async Task<IActionResult> Edit(string id)
    {
        var role = await _roleAdmin.GetRoleAsync(id);
        if (role == null)
        {
            TempData["Error"] = _localizer["roles.err.notFound"];
            return RedirectToAction(nameof(Index));
        }

        var model = await BuildAsync(role);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Roles.Manage)]
    public async Task<IActionResult> Edit(string id, string? name, string[]? permissions)
    {
        var role = await _roleAdmin.GetRoleAsync(id);
        if (role == null)
        {
            TempData["Error"] = _localizer["roles.err.notFound"];
            return RedirectToAction(nameof(Index));
        }
        if (role.IsProtected)
        {
            TempData["Error"] = _localizer["roles.err.protected"];
            return RedirectToAction(nameof(Index));
        }

        // Permissions the admin cannot grant are rendered disabled (so not posted). They keep their current state
        // instead of being silently revoked by a save.
        var probe = new RoleEditViewModel();
        await FillAllowedAsync(probe);
        var posted = (permissions ?? Array.Empty<string>()).Where(probe.Grantable.Contains)
            .Concat(role.Permissions.Where(k => !probe.Grantable.Contains(k)))
            .ToArray();

        var result = await _roleAdmin.UpdateRoleAsync(User, id, name ?? role.Name, posted);
        if (!result.Success)
        {
            var model = await BuildAsync(role);
            model.Name = name ?? role.Name;
            model.Selected = posted.ToHashSet(StringComparer.OrdinalIgnoreCase);
            ModelState.AddModelError(string.Empty, Msg(result.Error));
            return View(model);
        }

        TempData["Success"] = _localizer.Get("roles.msg.updated", (name ?? role.Name).Trim());
        return RedirectToAction(nameof(Edit), new { id = (name ?? role.Name).Trim() });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Roles.Manage)]
    public async Task<IActionResult> Delete(string id)
    {
        var result = await _roleAdmin.DeleteRoleAsync(User, id);
        if (result.Success)
            TempData["Success"] = _localizer.Get("roles.msg.deleted", id);
        else
            TempData["Error"] = Msg(result.Error);
        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------- helpers

    private async Task<RoleEditViewModel> BuildAsync(RoleDetail role)
    {
        var canManage = !role.IsProtected && HttpContext.RequestServices.GetRequiredService<IPermissionService>()
            .Has(User, Permissions.Roles.Manage);
        var model = new RoleEditViewModel
        {
            OriginalName = role.Name,
            Name = role.Name,
            IsProtected = role.IsProtected,
            IsSystem = role.IsSystem,
            UserCount = role.UserCount,
            CanManage = canManage,
            Selected = role.Permissions.ToHashSet(StringComparer.OrdinalIgnoreCase),
            Members = await _roleAdmin.GetRoleMembersAsync(role.Name, 25)
        };
        if (!role.IsProtected && !role.IsSystem)
        {
            var pending = await HttpContext.RequestServices.GetRequiredService<IPermissionCatalogReview>().GetPendingForRoleAsync(role.Name);
            model.PendingNew = pending.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        await FillAllowedAsync(model);
        return model;
    }

    /// <summary>Permissions the signed-in admin may hand out (all for SuperAdmin, otherwise only their own).</summary>
    private async Task FillAllowedAsync(RoleEditViewModel model)
    {
        var permissionService = HttpContext.RequestServices.GetRequiredService<IPermissionService>();
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty;
        if (await _roleAdmin.IsSuperAdminAsync(userId))
        {
            model.Grantable = Permissions.AllKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            model.Grantable = (await permissionService.GetUserPermissionsAsync(userId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    private string Msg(string? key) =>
        string.IsNullOrEmpty(key) ? _localizer["shared.error.generic"] : (_localizer.Exists(key) ? _localizer[key] : key);
}

public class RoleIndexViewModel
{
    public List<RoleSummary> Roles { get; set; } = new();
    /// <summary>Custom role name to new catalog permissions it has not reviewed (G4 badge).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> PendingNew { get; set; } =
        new Dictionary<string, IReadOnlyList<string>>();
}

public class RoleEditViewModel
{
    public bool IsNew { get; set; }
    public string OriginalName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsProtected { get; set; }
    public bool IsSystem { get; set; }
    public bool CanManage { get; set; }
    public int UserCount { get; set; }
    public HashSet<string> Selected { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Keys the current admin may tick (escalation guard); others are shown disabled.</summary>
    public HashSet<string> Grantable { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<RoleMember> Members { get; set; } = Array.Empty<RoleMember>();
    /// <summary>New catalog permissions this custom role has not reviewed yet (G4).</summary>
    public HashSet<string> PendingNew { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
