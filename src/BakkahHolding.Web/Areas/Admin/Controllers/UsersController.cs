using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// User administration (module M4): list, role assignment, effective permissions, deactivate / reactivate and
/// permission-aware impersonation. Every action carries its own [HasPermission]; there is deliberately no class
/// level floor because StopImpersonating must work for the impersonated (non-admin) user.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class UsersController : Controller
{
    private const string SessionOriginalUserId = "OriginalUserId";
    private const string SessionOriginalUserEmail = "OriginalUserEmail";
    private const string SessionIsImpersonating = "IsImpersonating";
    private const string SessionImpersonatedUserId = "ImpersonatedUserId";

    private readonly IUserManagementService _userManagementService;

    // UserManager/SignInManager stay directly injected here ONLY for the impersonation flow below:
    // SignInManager.SignInAsync/SignOutAsync operate on the current request's auth cookie and need a
    // concrete ApplicationUser instance, which a DTO-returning Application-layer service cannot hand
    // back (see IUserManagementService's header comment for why). Every other action in this
    // controller goes through IUserManagementService and touches no Identity types directly.
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ILogger<UsersController> _logger;
    private readonly IAuditLogService _auditLog;
    private readonly IRoleAdministrationService _roleAdmin;
    private readonly IRolePermissionService _rolePermissions;
    private readonly IPermissionService _permissions;
    private readonly ILocalizer _localizer;

    public UsersController(
        IUserManagementService userManagementService,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ILogger<UsersController> logger,
        IAuditLogService auditLog,
        IRoleAdministrationService roleAdmin,
        IRolePermissionService rolePermissions,
        IPermissionService permissions,
        ILocalizer localizer)
    {
        _userManagementService = userManagementService;
        _userManager = userManager;
        _signInManager = signInManager;
        _logger = logger;
        _auditLog = auditLog;
        _roleAdmin = roleAdmin;
        _rolePermissions = rolePermissions;
        _permissions = permissions;
        _localizer = localizer;
    }

    [HasPermission(Permissions.Users.View)]
    public async Task<IActionResult> Index(string? searchTerm, string? roleFilter, int page = 1)
    {
        const int pageSize = AppConstants.Pagination.DefaultPageSize;
        if (page < 1) page = 1;

        var (users, totalUsers) = await _userManagementService.GetPagedUsersAsync(searchTerm, roleFilter, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalUsers / (double)pageSize);
        var roles = await _rolePermissions.GetRolesAsync();

        var viewModel = new UserListViewModel
        {
            Users = users.Select(u => new UserListItemViewModel
            {
                Id = u.Id,
                Email = u.Email,
                FirstName = u.FirstName,
                LastName = u.LastName,
                PhoneNumber = u.PhoneNumber,
                Roles = u.Roles,
                CreatedAt = u.CreatedAt,
                EmailConfirmed = u.EmailConfirmed,
                IsActive = u.IsActive
            }).ToList(),
            SearchTerm = searchTerm,
            RoleFilter = roleFilter,
            CurrentPage = page,
            TotalPages = totalPages,
            TotalUsers = totalUsers,
            AvailableRoles = roles.Select(r => r.Name).OrderBy(n => n).ToList()
        };

        return View(viewModel);
    }

    /// <summary>Old link kept for bookmarks: role assignment now lives at /Admin/Users/Roles/{id}.</summary>
    [HasPermission(Permissions.Users.AssignRoles)]
    public IActionResult Edit(string id) => RedirectToAction(nameof(Roles), new { id });

    [HasPermission(Permissions.Users.AssignRoles)]
    public async Task<IActionResult> Roles(string id)
    {
        var model = await BuildRolesModelAsync(id);
        if (model == null)
        {
            TempData["Error"] = _localizer["roles.err.userNotFound"];
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Users.AssignRoles)]
    public async Task<IActionResult> Roles(EditUserRolesViewModel model)
    {
        var roleSelections = (model.Roles ?? new List<RoleSelectionViewModel>())
            .Select(r => (r.RoleName, r.IsSelected)).ToList();
        var (success, message, redirectToEdit) = await _userManagementService.UpdateUserRolesAsync(model.UserId, User, roleSelections);

        var info = await _userManagementService.GetUserRoleEditInfoAsync(model.UserId);
        var text = Msg(message, info?.Email ?? string.Empty);

        if (!success)
        {
            TempData["Error"] = text;
            return redirectToEdit
                ? RedirectToAction(nameof(Roles), new { id = model.UserId })
                : RedirectToAction(nameof(Index));
        }

        TempData["Success"] = text;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The effective permissions of any user (which roles grant what), for admins who review access.</summary>
    [HasPermission(Permissions.Users.View)]
    public async Task<IActionResult> EffectiveAccess(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null)
        {
            TempData["Error"] = _localizer["roles.err.userNotFound"];
            return RedirectToAction(nameof(Index));
        }

        var effective = await _roleAdmin.GetEffectivePermissionsAsync(user.Id);
        return View(new UserPermissionsViewModel
        {
            UserId = user.Id,
            Email = user.Email ?? string.Empty,
            FullName = (user.FirstName + " " + user.LastName).Trim(),
            Effective = effective
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Users.Impersonate)]
    public async Task<IActionResult> Impersonate(string userId)
    {
        var currentUser = await _userManager.GetUserAsync(User);
        if (currentUser == null)
        {
            return RedirectToAction(nameof(Index));
        }

        // No nested impersonation: stop the current one first.
        if (HttpContext.Session.GetString(SessionIsImpersonating) == "true")
        {
            TempData["Error"] = _localizer["roles.err.alreadyImpersonating"];
            return RedirectToAction(nameof(Index));
        }

        var targetUser = string.IsNullOrWhiteSpace(userId) ? null : await _userManager.FindByIdAsync(userId);
        if (targetUser == null)
        {
            TempData["Error"] = _localizer["roles.err.userNotFound"];
            return RedirectToAction(nameof(Index));
        }

        if (targetUser.Id == currentUser.Id)
        {
            TempData["Error"] = _localizer["roles.err.impersonateSelf"];
            return RedirectToAction(nameof(Index));
        }

        if (!targetUser.IsActive)
        {
            TempData["Error"] = _localizer["roles.err.impersonateInactive"];
            return RedirectToAction(nameof(Index));
        }

        // Permission-aware: you can only become someone whose permissions are all ones you hold yourself
        // (a SuperAdmin can become anyone; nobody else can become a SuperAdmin).
        if (!await _roleAdmin.CanActOnUserAsync(User, targetUser.Id))
        {
            await _auditLog.LogAsync(RoleAuditActions.ImpersonationDenied, "User", targetUser.Id,
                $"{Security.AuditingSignInManager.DisplayName(currentUser)} was refused impersonation of {targetUser.Email} (target holds permissions the requester does not).");
            TempData["Error"] = _localizer["roles.err.impersonateDenied"];
            return RedirectToAction(nameof(Index));
        }

        // Store original admin user ID in session for later
        HttpContext.Session.SetString(SessionOriginalUserId, currentUser.Id);
        HttpContext.Session.SetString(SessionOriginalUserEmail, currentUser.Email ?? string.Empty);
        HttpContext.Session.SetString(SessionIsImpersonating, "true");
        HttpContext.Session.SetString(SessionImpersonatedUserId, targetUser.Id);

        // Sign out current user and sign in as target user (recorded below as one impersonation event)
        HttpContext.Items[Security.AuditingSignInManager.SuppressItemKey] = true;
        await _signInManager.SignOutAsync();
        await _signInManager.SignInAsync(targetUser, isPersistent: false);

        _logger.LogWarning("Admin {AdminEmail} started impersonating user {UserEmail}",
            currentUser.Email, targetUser.Email);

        await _auditLog.LogAsync(Domain.Entities.AuditActions.Impersonate, "User", targetUser.Id,
            $"{Security.AuditingSignInManager.DisplayName(currentUser)} started impersonating {Security.AuditingSignInManager.DisplayName(targetUser)} ({targetUser.Email})",
            null,
            new AuditActor
            {
                UserId = currentUser.Id,
                UserName = Security.AuditingSignInManager.DisplayName(currentUser),
                Email = currentUser.Email,
                Roles = string.Join(", ", await _userManager.GetRolesAsync(currentUser))
            });

        TempData["Info"] = _localizer.Get("roles.msg.impersonating", $"{targetUser.FirstName} {targetUser.LastName}".Trim());

        // Land on the dashboard the target can actually open (decided by permissions, not by role names).
        var perms = await _permissions.GetUserPermissionsAsync(targetUser.Id);
        if (perms.Contains(Permissions.Dashboard.View) || await _roleAdmin.IsSuperAdminAsync(targetUser.Id))
        {
            return Redirect(AppConstants.Routes.AdminDashboard);
        }
        if (perms.Contains(Permissions.Agent.Dashboard))
        {
            return Redirect(AppConstants.Routes.AgentDashboard);
        }
        if (perms.Contains(Permissions.Customer.Dashboard))
        {
            return Redirect(AppConstants.Routes.UserDashboard);
        }
        return Redirect(AppConstants.Routes.Home);
    }

    /// <summary>
    /// Any signed-in user may call this, because the impersonated account usually has no admin permission.
    /// It only works for the exact account recorded as impersonated in this session (checked below).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize]
    public async Task<IActionResult> StopImpersonating()
    {
        var originalUserId = HttpContext.Session.GetString(SessionOriginalUserId);
        var originalUserEmail = HttpContext.Session.GetString(SessionOriginalUserEmail);
        var impersonatedUserId = HttpContext.Session.GetString(SessionImpersonatedUserId);

        // Only the user who is actually being impersonated may switch back. Without this, anyone holding
        // the session cookie (e.g. after the impersonated account logged out on a shared PC) could
        // become the admin.
        if (string.IsNullOrEmpty(originalUserId) || string.IsNullOrEmpty(impersonatedUserId) ||
            User.Identity?.IsAuthenticated != true || _userManager.GetUserId(User) != impersonatedUserId)
        {
            ClearImpersonationSession();
            return Redirect(AppConstants.Routes.Home);
        }

        var originalUser = await _userManager.FindByIdAsync(originalUserId);
        if (originalUser == null || !originalUser.IsActive)
        {
            ClearImpersonationSession();
            return Redirect(AppConstants.Routes.Home);
        }

        ClearImpersonationSession();

        // Sign back in as original admin
        var impersonatedName = User.Identity?.Name;
        HttpContext.Items[Security.AuditingSignInManager.SuppressItemKey] = true;
        await _signInManager.SignOutAsync();
        await _signInManager.SignInAsync(originalUser, isPersistent: false);

        _logger.LogInformation("Admin {AdminEmail} stopped impersonating", originalUserEmail);

        await _auditLog.LogAsync(Domain.Entities.AuditActions.Impersonate, "User", originalUser.Id,
            $"{Security.AuditingSignInManager.DisplayName(originalUser)} stopped impersonating {impersonatedName}",
            null,
            new AuditActor
            {
                UserId = originalUser.Id,
                UserName = Security.AuditingSignInManager.DisplayName(originalUser),
                Email = originalUser.Email,
                Roles = string.Join(", ", await _userManager.GetRolesAsync(originalUser))
            });

        TempData["Success"] = _localizer["roles.msg.impersonationStopped"];

        // The original account may have lost its dashboard permission meanwhile: send it where it can go.
        if (await _permissions.HasPermissionAsync(User, Permissions.Dashboard.View)
            || await _roleAdmin.IsSuperAdminAsync(originalUser.Id))
        {
            return Redirect(AppConstants.Routes.AdminDashboard);
        }
        return Redirect(AppConstants.Routes.UserDashboard);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Users.Delete)]
    public async Task<IActionResult> Deactivate(string id, string? reason)
    {
        var (success, message) = await _userManagementService.DeactivateUserAsync(id, reason, User);

        TempData[success ? "Success" : "Error"] = Msg(message, string.Empty);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Users.Edit)]
    public async Task<IActionResult> Reactivate(string id)
    {
        var (success, message) = await _userManagementService.ReactivateUserAsync(id, User);

        TempData[success ? "Success" : "Error"] = Msg(message, string.Empty);
        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------- helpers

    private void ClearImpersonationSession()
    {
        HttpContext.Session.Remove(SessionOriginalUserId);
        HttpContext.Session.Remove(SessionOriginalUserEmail);
        HttpContext.Session.Remove(SessionIsImpersonating);
        HttpContext.Session.Remove(SessionImpersonatedUserId);
    }

    private string Msg(string? key, string arg) =>
        string.IsNullOrEmpty(key) ? _localizer["shared.error.generic"] : (_localizer.Exists(key) ? _localizer.Get(key, arg) : key);

    private async Task<EditUserRolesViewModel?> BuildRolesModelAsync(string id)
    {
        var info = await _userManagementService.GetUserRoleEditInfoAsync(id);
        if (info == null) return null;

        var assignable = await _roleAdmin.GetAssignableRoleNamesAsync(User);
        var effective = await _roleAdmin.GetEffectivePermissionsAsync(info.UserId);
        var summaries = (await _rolePermissions.GetRolesAsync()).ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);

        return new EditUserRolesViewModel
        {
            UserId = info.UserId,
            Email = info.Email,
            FirstName = info.FirstName,
            LastName = info.LastName,
            Effective = effective,
            Roles = info.Roles
                .OrderByDescending(r => RoleNames.IsProtected(r.RoleName))
                .ThenBy(r => r.RoleName)
                .Select(r => new RoleSelectionViewModel
                {
                    RoleName = r.RoleName,
                    IsSelected = r.IsSelected,
                    CanChange = assignable.Contains(r.RoleName),
                    IsSystem = summaries.TryGetValue(r.RoleName, out var s) && s.IsSystem,
                    PermissionCount = summaries.TryGetValue(r.RoleName, out var s2) ? s2.PermissionCount : 0
                }).ToList()
        };
    }
}

// View Models
public class UserListViewModel
{
    public List<UserListItemViewModel> Users { get; set; } = new();
    public string? SearchTerm { get; set; }
    public string? RoleFilter { get; set; }
    public int CurrentPage { get; set; }
    public int TotalPages { get; set; }
    public int TotalUsers { get; set; }
    public List<string> AvailableRoles { get; set; } = new();
}

public class UserListItemViewModel
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public List<string> Roles { get; set; } = new();
    public DateTime? CreatedAt { get; set; }
    public bool EmailConfirmed { get; set; }
    public bool IsActive { get; set; }
}

public class EditUserRolesViewModel
{
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public List<RoleSelectionViewModel> Roles { get; set; } = new();
    public EffectivePermissions? Effective { get; set; }
}

public class RoleSelectionViewModel
{
    public string RoleName { get; set; } = string.Empty;
    public bool IsSelected { get; set; }
    /// <summary>False when the signed-in admin may not grant or revoke this role (escalation guard).</summary>
    public bool CanChange { get; set; }
    public bool IsSystem { get; set; }
    public int PermissionCount { get; set; }
}

public class UserPermissionsViewModel
{
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public EffectivePermissions Effective { get; set; } = new(false, Array.Empty<string>(), new Dictionary<string, IReadOnlyList<string>>());
}
