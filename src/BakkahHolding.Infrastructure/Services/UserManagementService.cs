using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services;

// Implements Application.Interfaces.IUserManagementService. Lives here (not in
// BakkahHolding.Application.Services, unlike every other XxxService) because it needs
// UserManager<ApplicationUser>, RoleManager<IdentityRole> and the raw Identity Roles/UserRoles
// tables via ApplicationDbContext - all Infrastructure-only types that Application cannot see.
// See the comment on IUserManagementService for the full explanation.
public class UserManagementService : IUserManagementService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly ApplicationDbContext _context;
    private readonly ILogger<UserManagementService> _logger;
    private readonly IRoleAdministrationService _roleAdmin;
    private readonly IPermissionService _permissions;
    private readonly IAuditLogService _audit;

    public UserManagementService(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        ApplicationDbContext context,
        ILogger<UserManagementService> logger,
        IRoleAdministrationService roleAdmin,
        IPermissionService permissions,
        IAuditLogService audit)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _context = context;
        _logger = logger;
        _roleAdmin = roleAdmin;
        _permissions = permissions;
        _audit = audit;
    }

    public async Task<(List<UserSummary> Users, int TotalUsers)> GetPagedUsersAsync(string? searchTerm, string? roleFilter, int page, int pageSize)
    {
        var usersQuery = _userManager.Users.AsQueryable();

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            usersQuery = usersQuery.Where(u =>
                u.Email!.Contains(searchTerm) ||
                u.FirstName.Contains(searchTerm) ||
                u.LastName.Contains(searchTerm));
        }

        if (!string.IsNullOrWhiteSpace(roleFilter))
        {
            usersQuery = usersQuery.Where(u => _context.UserRoles.Any(ur => ur.UserId == u.Id
                && _context.Roles.Any(r => r.Id == ur.RoleId && r.Name == roleFilter)));
        }

        var totalUsers = await usersQuery.CountAsync();

        var users = await usersQuery
            .OrderByDescending(u => u.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        // Get roles for all users on this page in a single batched query instead of one query per user
        var userIds = users.Select(u => u.Id).ToList();
        var rolePairs = await _context.UserRoles
            .Where(ur => userIds.Contains(ur.UserId))
            .Join(_context.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
            .ToListAsync();
        // Grouped in memory: EF cannot translate GroupBy + nested ToList to SQL (the admin user list answered 500).
        var rolesByUserId = rolePairs.GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Name!).ToList());

        var userSummaries = new List<UserSummary>();
        foreach (var user in users)
        {
            var roles = rolesByUserId.TryGetValue(user.Id, out var userRoles) ? userRoles : new List<string>();

            userSummaries.Add(new UserSummary
            {
                Id = user.Id,
                Email = user.Email!,
                FirstName = user.FirstName,
                LastName = user.LastName,
                PhoneNumber = user.PhoneNumber,
                Roles = roles,
                CreatedAt = user.CreatedAt,
                EmailConfirmed = user.EmailConfirmed,
                IsActive = user.IsActive
            });
        }

        return (userSummaries, totalUsers);
    }

    public async Task<UserRoleEditInfo?> GetUserRoleEditInfoAsync(string userId)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            return null;
        }

        var userRoles = await _userManager.GetRolesAsync(user);
        var allRoles = await _roleManager.Roles.ToListAsync();

        return new UserRoleEditInfo
        {
            UserId = user.Id,
            Email = user.Email!,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Roles = allRoles.Select(r => (r.Name!, userRoles.Contains(r.Name!))).ToList()
        };
    }

    // All messages returned below are localization keys (roles.err.* / roles.msg.*); the controller resolves them.
    public async Task<(bool Success, string Message, bool RedirectToEdit)> UpdateUserRolesAsync(
        string userId, ClaimsPrincipal currentUser, List<(string RoleName, bool IsSelected)> roleSelections)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            return (false, "roles.err.userNotFound", false);
        }

        var currentAppUser = await _userManager.GetUserAsync(currentUser);
        if (currentAppUser == null)
        {
            return (false, "roles.err.notSignedIn", false);
        }

        var actorIsSuper = await _roleAdmin.IsSuperAdminAsync(currentAppUser.Id);
        var targetIsSuper = await _roleAdmin.IsSuperAdminAsync(user.Id);

        // Only a SuperAdmin may change the roles of a SuperAdmin.
        if (targetIsSuper && !actorIsSuper)
        {
            return (false, "roles.err.cannotManageUser", true);
        }

        // Only roles that exist are considered (posted names are never trusted).
        var existingRoles = (await _roleManager.Roles.Select(r => r.Name!).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selections = roleSelections
            .Where(r => !string.IsNullOrWhiteSpace(r.RoleName) && existingRoles.Contains(r.RoleName))
            .GroupBy(r => r.RoleName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .ToList();

        var currentRoles = await _userManager.GetRolesAsync(user);
        var currentSet = currentRoles.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var rolesToAdd = selections.Where(r => r.IsSelected && !currentSet.Contains(r.RoleName)).Select(r => r.RoleName).ToList();
        var rolesToRemove = selections.Where(r => !r.IsSelected && currentSet.Contains(r.RoleName)).Select(r => r.RoleName).ToList();

        if (rolesToAdd.Count == 0 && rolesToRemove.Count == 0)
        {
            return (true, "roles.msg.rolesUnchanged", false);
        }

        // Privilege escalation guard: a non-SuperAdmin can only grant or revoke roles that carry no permission
        // they do not hold themselves (and never SuperAdmin).
        var assignable = await _roleAdmin.GetAssignableRoleNamesAsync(currentUser);
        if (rolesToAdd.Concat(rolesToRemove).Any(r => !assignable.Contains(r)))
        {
            await _audit.LogAsync(RoleAuditActions.UserRolesChanged, "User", user.Id,
                "Refused: " + currentAppUser.Email + " tried to change roles of " + user.Email + " beyond their own permissions.",
                new { Refused = true, Add = rolesToAdd, Remove = rolesToRemove });
            return (false, "roles.err.cannotAssign", true);
        }

        var removesSuperAdmin = rolesToRemove.Contains(RoleNames.SuperAdmin, StringComparer.OrdinalIgnoreCase);
        if (removesSuperAdmin)
        {
            if (currentAppUser.Id == user.Id)
            {
                return (false, "roles.err.selfSuperAdmin", true);
            }
            if (await CountOtherActiveSuperAdminsAsync(user.Id) == 0)
            {
                return (false, "roles.err.lastSuperAdmin", true);
            }
        }

        if (rolesToRemove.Count > 0)
        {
            var removed = await _userManager.RemoveFromRolesAsync(user, rolesToRemove);
            if (!removed.Succeeded)
            {
                return (false, "roles.err.updateFailed", true);
            }
        }

        if (rolesToAdd.Count > 0)
        {
            var added = await _userManager.AddToRolesAsync(user, rolesToAdd);
            if (!added.Succeeded)
            {
                // roll back what was removed so the user is never left with a half-applied change
                if (rolesToRemove.Count > 0) await _userManager.AddToRolesAsync(user, rolesToRemove);
                return (false, "roles.err.updateFailed", true);
            }
        }

        // Make the change effective at once: drop cached permission sets and invalidate the user's sign-in cookie
        // (a removed SuperAdmin role would otherwise live on in the cookie until the next stamp check).
        await _userManager.UpdateSecurityStampAsync(user);
        _permissions.InvalidateAll();

        _logger.LogInformation("User {AdminEmail} updated roles for {UserEmail}. Added: {Added}, Removed: {Removed}",
            currentAppUser.Email, user.Email, string.Join(", ", rolesToAdd), string.Join(", ", rolesToRemove));

        await _audit.LogAsync(RoleAuditActions.UserRolesChanged, "User", user.Id,
            "Roles of " + user.Email + " changed: +[" + string.Join(", ", rolesToAdd) + "] -[" + string.Join(", ", rolesToRemove) + "]",
            new { User = user.Email, Added = rolesToAdd, Removed = rolesToRemove });

        return (true, "roles.msg.rolesUpdated", false);
    }

    public async Task<(bool Success, string Message)> DeactivateUserAsync(string userId, string? reason, ClaimsPrincipal currentUser)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            return (false, "roles.err.userNotFound");
        }

        var currentAppUser = await _userManager.GetUserAsync(currentUser);
        if (currentAppUser?.Id == user.Id)
        {
            return (false, "roles.err.selfDeactivate");
        }

        if (!await _roleAdmin.CanActOnUserAsync(currentUser, user.Id))
        {
            return (false, "roles.err.cannotManageUser");
        }

        if (await _roleAdmin.IsSuperAdminAsync(user.Id))
        {
            // only a SuperAdmin may deactivate a SuperAdmin, and never the last active one
            if (currentAppUser == null || !await _roleAdmin.IsSuperAdminAsync(currentAppUser.Id))
            {
                return (false, "roles.err.cannotManageUser");
            }
            if (await CountOtherActiveSuperAdminsAsync(user.Id) == 0)
            {
                return (false, "roles.err.lastSuperAdmin");
            }
        }

        user.IsActive = false;
        user.DeactivatedAt = DateTime.UtcNow;
        user.DeactivatedReason = string.IsNullOrWhiteSpace(reason) ? "Deactivated by administrator" : reason.Trim();
        user.DeactivatedBy = currentAppUser?.Email;

        var result = await _userManager.UpdateAsync(user);
        if (result.Succeeded)
        {
            // Invalidate cookies the user already holds (up to 30 days); the security-stamp check
            // signs them out on their next request after the validation interval.
            await _userManager.UpdateSecurityStampAsync(user);
            _permissions.InvalidateAll();
            _logger.LogWarning("Admin {AdminEmail} deactivated user {UserEmail}. Reason: {Reason}",
                currentAppUser?.Email, user.Email, user.DeactivatedReason);
            await _audit.LogAsync(RoleAuditActions.UserDeactivated, "User", user.Id,
                "User " + user.Email + " deactivated.", new { Reason = user.DeactivatedReason });
            return (true, "roles.msg.userDeactivated");
        }

        return (false, "roles.err.updateFailed");
    }

    public async Task<(bool Success, string Message)> ReactivateUserAsync(string userId, ClaimsPrincipal currentUser)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            return (false, "roles.err.userNotFound");
        }

        var currentAppUser = await _userManager.GetUserAsync(currentUser);

        if (!await _roleAdmin.CanActOnUserAsync(currentUser, user.Id))
        {
            return (false, "roles.err.cannotManageUser");
        }

        user.IsActive = true;
        user.DeactivatedAt = null;
        user.DeactivatedReason = null;
        user.DeactivatedBy = null;

        var result = await _userManager.UpdateAsync(user);
        if (result.Succeeded)
        {
            _logger.LogInformation("Admin {AdminEmail} reactivated user {UserEmail}", currentAppUser?.Email, user.Email);
            await _audit.LogAsync(RoleAuditActions.UserReactivated, "User", user.Id, "User " + user.Email + " reactivated.");
            return (true, "roles.msg.userReactivated");
        }

        return (false, "roles.err.updateFailed");
    }

    /// <summary>Active SuperAdmin accounts other than <paramref name="excludeUserId"/> (the "last Super Admin" guard).</summary>
    private async Task<int> CountOtherActiveSuperAdminsAsync(string excludeUserId)
    {
        return await (from ur in _context.UserRoles
                      join r in _context.Roles on ur.RoleId equals r.Id
                      join u in _context.Users on ur.UserId equals u.Id
                      where r.Name == RoleNames.SuperAdmin && u.Id != excludeUserId && u.IsActive
                      select u.Id).CountAsync();
    }
}
