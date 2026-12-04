using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Roles;

/// <summary>
/// Module M4. Validated, audited role administration with privilege-escalation guards.
/// All error texts returned from here are localization keys (roles.err.*).
/// </summary>
public sealed class RoleAdministrationService : IRoleAdministrationService
{
    private static readonly Regex NameRule = new(@"^[\p{L}\p{N}][\p{L}\p{N} _\-]{1,49}$", RegexOptions.Compiled);

    private readonly ApplicationDbContext _db;
    private readonly RoleManager<IdentityRole> _roles;
    private readonly IRolePermissionService _rolePermissions;
    private readonly IPermissionService _permissions;
    private readonly IAuditLogService _audit;

    public RoleAdministrationService(
        ApplicationDbContext db,
        RoleManager<IdentityRole> roles,
        IRolePermissionService rolePermissions,
        IPermissionService permissions,
        IAuditLogService audit)
    {
        _db = db;
        _roles = roles;
        _rolePermissions = rolePermissions;
        _permissions = permissions;
        _audit = audit;
    }

    // ------------------------------------------------------------------ reads

    public async Task<RoleDetail?> GetRoleAsync(string roleName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(roleName)) return null;
        var role = await _roles.FindByNameAsync(roleName);
        if (role == null) return null;
        var perms = await _rolePermissions.GetRolePermissionsAsync(role.Name!, ct);
        var count = await _db.UserRoles.CountAsync(ur => ur.RoleId == role.Id, ct);
        return new RoleDetail(role.Id, role.Name!, RoleNames.IsProtected(role.Name), IsSystem(role.Name), count, perms);
    }

    public async Task<IReadOnlyList<RoleMember>> GetRoleMembersAsync(string roleName, int take = 50, CancellationToken ct = default)
    {
        var role = await _roles.FindByNameAsync(roleName);
        if (role == null) return Array.Empty<RoleMember>();
        take = Math.Clamp(take, 1, 500);
        var rows = await (from ur in _db.UserRoles
                          where ur.RoleId == role.Id
                          join u in _db.Users on ur.UserId equals u.Id
                          orderby u.Email
                          select new { u.Id, u.Email, u.FirstName, u.LastName })
            .Take(take).ToListAsync(ct);
        return rows.Select(r => new RoleMember(r.Id, r.Email ?? "", (r.FirstName + " " + r.LastName).Trim())).ToList();
    }

    public async Task<EffectivePermissions> GetEffectivePermissionsAsync(string userId, CancellationToken ct = default)
    {
        var roles = await (from ur in _db.UserRoles
                           where ur.UserId == userId
                           join r in _db.Roles on ur.RoleId equals r.Id
                           select new { r.Id, r.Name }).ToListAsync(ct);
        var names = roles.Select(r => r.Name ?? "").Where(n => n.Length > 0).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        var granted = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var isSuper = roles.Any(r => RoleNames.IsProtected(r.Name));
        if (isSuper)
        {
            foreach (var key in Permissions.AllKeys) granted[key] = new[] { RoleNames.SuperAdmin };
            return new EffectivePermissions(true, names, granted);
        }

        var ids = roles.Select(r => r.Id).ToList();
        var claims = await _db.RoleClaims
            .Where(c => c.ClaimType == RoleNames.PermissionClaimType && ids.Contains(c.RoleId) && c.ClaimValue != null)
            .Select(c => new { c.RoleId, c.ClaimValue })
            .ToListAsync(ct);
        var nameById = roles.ToDictionary(r => r.Id, r => r.Name ?? "");
        foreach (var grp in claims.Where(c => Permissions.IsKnown(c.ClaimValue)).GroupBy(c => c.ClaimValue!, StringComparer.OrdinalIgnoreCase))
        {
            granted[grp.Key] = grp.Select(c => nameById[c.RoleId]).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
        return new EffectivePermissions(false, names, granted);
    }

    public async Task<bool> IsSuperAdminAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(userId)) return false;
        return await (from ur in _db.UserRoles
                      where ur.UserId == userId
                      join r in _db.Roles on ur.RoleId equals r.Id
                      where r.Name == RoleNames.SuperAdmin
                      select ur.UserId).AnyAsync(ct);
    }

    public async Task<IReadOnlySet<string>> GetAssignableRoleNamesAsync(ClaimsPrincipal actor, CancellationToken ct = default)
    {
        var (actorId, isSuper, actorPerms) = await ResolveActorAsync(actor, ct);
        if (string.IsNullOrEmpty(actorId)) return new HashSet<string>();
        var all = await _db.Roles.AsNoTracking().Select(r => new { r.Id, r.Name }).ToListAsync(ct);
        if (isSuper) return new HashSet<string>(all.Select(r => r.Name!), StringComparer.OrdinalIgnoreCase);

        var claims = await _db.RoleClaims
            .Where(c => c.ClaimType == RoleNames.PermissionClaimType && c.ClaimValue != null)
            .Select(c => new { c.RoleId, c.ClaimValue })
            .ToListAsync(ct);
        var byRole = claims.GroupBy(c => c.RoleId).ToDictionary(g => g.Key, g => g.Select(c => c.ClaimValue!).ToList());

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in all)
        {
            if (RoleNames.IsProtected(r.Name)) continue;
            var perms = byRole.TryGetValue(r.Id, out var p) ? p : new List<string>();
            if (perms.All(actorPerms.Contains)) result.Add(r.Name!);
        }
        return result;
    }

    public async Task<bool> CanActOnUserAsync(ClaimsPrincipal actor, string targetUserId, CancellationToken ct = default)
    {
        var (actorId, isSuper, actorPerms) = await ResolveActorAsync(actor, ct);
        if (string.IsNullOrEmpty(actorId) || string.IsNullOrEmpty(targetUserId)) return false;
        if (isSuper) return true;
        if (await IsSuperAdminAsync(targetUserId, ct)) return false;
        var targetPerms = await _permissions.GetUserPermissionsAsync(targetUserId, ct);
        return targetPerms.All(actorPerms.Contains);
    }

    // ------------------------------------------------------------------ writes

    public async Task<RoleOperationResult> CreateRoleAsync(ClaimsPrincipal actor, string roleName, IEnumerable<string> permissionKeys, CancellationToken ct = default)
    {
        roleName = (roleName ?? "").Trim();
        var nameError = ValidateName(roleName);
        if (nameError != null) return RoleOperationResult.Fail(nameError);
        if (await _roles.RoleExistsAsync(roleName)) return RoleOperationResult.Fail("roles.err.nameExists");

        var keys = Normalize(permissionKeys);
        var (actorId, isSuper, actorPerms) = await ResolveActorAsync(actor, ct);
        if (string.IsNullOrEmpty(actorId)) return RoleOperationResult.Fail("roles.err.notSignedIn");
        if (!isSuper && keys.Any(k => !actorPerms.Contains(k))) return RoleOperationResult.Fail("roles.err.escalation");

        var result = await _rolePermissions.CreateRoleAsync(roleName, WithImpliedView(keys), ct);
        if (!result.Success) return result;

        var created = await _roles.FindByNameAsync(roleName);
        await _audit.LogAsync(RoleAuditActions.RoleCreated, "Role", created?.Id,
            "Role '" + roleName + "' created with " + keys.Count + " permission(s).",
            new { Role = roleName, Permissions = keys.OrderBy(k => k).ToList() });
        return result;
    }

    public async Task<RoleOperationResult> UpdateRoleAsync(ClaimsPrincipal actor, string roleName, string newName, IEnumerable<string> permissionKeys, CancellationToken ct = default)
    {
        var role = string.IsNullOrWhiteSpace(roleName) ? null : await _roles.FindByNameAsync(roleName);
        if (role == null) return RoleOperationResult.Fail("roles.err.notFound");
        if (RoleNames.IsProtected(role.Name)) return RoleOperationResult.Fail("roles.err.protected");

        var (actorId, isSuper, actorPerms) = await ResolveActorAsync(actor, ct);
        if (string.IsNullOrEmpty(actorId)) return RoleOperationResult.Fail("roles.err.notSignedIn");

        var keys = Normalize(permissionKeys);
        var before = await _rolePermissions.GetRolePermissionsAsync(role.Name!, ct);
        var added = keys.Where(k => !before.Contains(k)).ToList();
        var removed = before.Where(k => !keys.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();

        if (!isSuper && added.Any(k => !actorPerms.Contains(k))) return RoleOperationResult.Fail("roles.err.escalation");

        var oldName = role.Name!;
        newName = (newName ?? "").Trim();
        var renamed = false;
        if (!string.IsNullOrEmpty(newName) && !string.Equals(newName, oldName, StringComparison.Ordinal))
        {
            if (IsSystem(oldName)) return RoleOperationResult.Fail("roles.err.systemRename");
            var nameError = ValidateName(newName);
            if (nameError != null) return RoleOperationResult.Fail(nameError);
            var rename = await _rolePermissions.RenameRoleAsync(oldName, newName, ct);
            if (!rename.Success) return rename;
            renamed = true;
        }

        try
        {
            await _rolePermissions.SetRolePermissionsAsync(renamed ? newName : oldName, WithImpliedView(keys), ct);
        }
        catch (InvalidOperationException)
        {
            return RoleOperationResult.Fail("roles.err.notFound");
        }

        // Role claims changed: users holding this role must pick the change up now, not after the 2 minute cache.
        _permissions.InvalidateAll();

        var summary = "Role '" + oldName + "' updated: " + added.Count + " permission(s) granted, " + removed.Count + " revoked"
                      + (renamed ? ", renamed to '" + newName + "'." : ".");
        await _audit.LogAsync(RoleAuditActions.RoleUpdated, "Role", role.Id, summary,
            new
            {
                Role = renamed ? newName : oldName,
                RenamedFrom = renamed ? oldName : null,
                Granted = added.OrderBy(k => k).ToList(),
                Revoked = removed.OrderBy(k => k).ToList()
            });
        return RoleOperationResult.Ok();
    }

    public async Task<RoleOperationResult> DeleteRoleAsync(ClaimsPrincipal actor, string roleName, CancellationToken ct = default)
    {
        var role = string.IsNullOrWhiteSpace(roleName) ? null : await _roles.FindByNameAsync(roleName);
        if (role == null) return RoleOperationResult.Fail("roles.err.notFound");
        if (RoleNames.IsProtected(role.Name) || IsSystem(role.Name)) return RoleOperationResult.Fail("roles.err.systemDelete");
        if (await _db.UserRoles.AnyAsync(ur => ur.RoleId == role.Id, ct)) return RoleOperationResult.Fail("roles.err.hasUsers");

        var (actorId, _, _) = await ResolveActorAsync(actor, ct);
        if (string.IsNullOrEmpty(actorId)) return RoleOperationResult.Fail("roles.err.notSignedIn");

        var perms = await _rolePermissions.GetRolePermissionsAsync(role.Name!, ct);
        var result = await _rolePermissions.DeleteRoleAsync(role.Name!, ct);
        if (!result.Success) return result;

        await _audit.LogAsync(RoleAuditActions.RoleDeleted, "Role", role.Id, "Role '" + role.Name + "' deleted.",
            new { Role = role.Name, Permissions = perms.OrderBy(k => k).ToList() });
        return result;
    }

    // ------------------------------------------------------------------ helpers

    private static bool IsSystem(string? name) =>
        RoleNames.SystemRoles.Contains(name ?? "", StringComparer.OrdinalIgnoreCase);

    private static string? ValidateName(string name)
    {
        if (name.Length is < 2 or > 50 || !NameRule.IsMatch(name)) return "roles.err.nameInvalid";
        if (string.Equals(name, RoleNames.LegacyAdmin, StringComparison.OrdinalIgnoreCase)) return "roles.err.nameReserved";
        return null;
    }

    /// <summary>Admin controllers stack a class-level "x.view" with action keys (AND), so a role holding x.create/edit/manage
    /// without x.view would get 403 everywhere. Selecting a dependent key therefore also grants the matching View key.</summary>
    private static readonly HashSet<string> ViewStackedModules = new(StringComparer.Ordinal)
    {
        "blogs", "agents", "projects", "properties", "contacts", "campaigns", "consults", "faqs", "testimonials", "newsletter", "careers", "team"
    };

    internal static List<string> WithImpliedView(List<string> keys)
    {
        var result = new List<string>(keys);
        foreach (var k in keys)
        {
            var dot = k.IndexOf('.');
            if (dot <= 0 || k.EndsWith(".view", StringComparison.Ordinal)) continue;
            if (!ViewStackedModules.Contains(k[..dot])) continue;
            var view = k[..dot] + ".view";
            if (Permissions.IsKnown(view) && !result.Contains(view, StringComparer.Ordinal)) result.Add(view);
        }
        return result;
    }

    private static List<string> Normalize(IEnumerable<string>? keys) =>
        (keys ?? Array.Empty<string>())
            .Where(Permissions.IsKnown)
            .Select(k => Permissions.Definitions.First(d => string.Equals(d.Key, k, StringComparison.OrdinalIgnoreCase)).Key)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private async Task<(string? Id, bool IsSuper, IReadOnlySet<string> Perms)> ResolveActorAsync(ClaimsPrincipal actor, CancellationToken ct)
    {
        var id = actor?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(id) || actor?.Identity?.IsAuthenticated != true)
            return (null, false, new HashSet<string>());
        var isSuper = await IsSuperAdminAsync(id, ct);
        var perms = await _permissions.GetUserPermissionsAsync(id, ct);
        return (id, isSuper, perms);
    }
}
