using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// Read-only view of the audit trail. There is deliberately no create/edit/delete action here:
/// entries are written by the application and can never be changed or removed.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Audit.View)]
public class AuditLogsController : Controller
{
    private readonly IAuditLogService _auditLog;
    private readonly IRolePermissionService _rolePermissions;
    private readonly ILocalizer _localizer;

    public AuditLogsController(IAuditLogService auditLog, IRolePermissionService rolePermissions, ILocalizer localizer)
    {
        _auditLog = auditLog;
        _rolePermissions = rolePermissions;
        _localizer = localizer;
    }

    public async Task<IActionResult> Index(string? search, string? user, string? role, string? auditAction,
        string? entityType, string? entityId, DateTime? from, DateTime? to, int page = 1)
    {
        var result = await _auditLog.SearchAsync(new AuditLogQuery
        {
            Search = search,
            User = user,
            Role = role,
            Action = auditAction,
            EntityType = entityType,
            EntityId = entityId,
            // Dates are picked in local (Bangladesh) time; "to" includes the whole day.
            FromUtc = from.HasValue ? DisplayTime.LocalDateToUtc(from.Value) : null,
            ToUtc = to.HasValue ? DisplayTime.LocalDateToUtc(to.Value.AddDays(1)) : null,
            Page = page,
            PageSize = 50
        });

        var options = await _auditLog.GetFilterOptionsAsync();

        ViewBag.Search = search;
        ViewBag.User = user;
        ViewBag.Role = role;
        ViewBag.AuditAction = auditAction;
        ViewBag.EntityType = entityType;
        ViewBag.EntityId = entityId;
        ViewBag.From = from?.ToString("yyyy-MM-dd");
        ViewBag.To = to?.ToString("yyyy-MM-dd");
        ViewBag.CurrentPage = Math.Clamp(page, 1, result.TotalPages);
        ViewBag.TotalPages = result.TotalPages;
        ViewBag.TotalItems = result.TotalItems;
        ViewBag.Actions = options.Actions;
        ViewBag.EntityTypes = options.EntityTypes;
        ViewBag.RoleNames = (await _rolePermissions.GetRolesAsync()).Select(r => r.Name).OrderBy(n => n).ToList();

        return View(result.Items);
    }

    public async Task<IActionResult> Details(long id)
    {
        var entry = await _auditLog.GetByIdAsync(id);
        if (entry == null)
        {
            TempData["Error"] = _localizer["roles.audit.notFound"];
            return RedirectToAction(nameof(Index));
        }

        return View(entry);
    }
}
