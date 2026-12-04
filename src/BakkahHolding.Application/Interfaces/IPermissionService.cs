using System.Security.Claims;

namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// Resolves what the current user may do. A user's permissions are the union of the "permission" role claims
/// of all their roles; the SuperAdmin role has every permission. Results are cached (per request and in memory)
/// and invalidated when roles or role permissions change.
/// </summary>
public interface IPermissionService
{
    /// <summary>All permission keys the user holds (SuperAdmin: every catalog key).</summary>
    Task<IReadOnlySet<string>> GetUserPermissionsAsync(string userId, CancellationToken ct = default);

    /// <summary>True when the principal is SuperAdmin or holds the permission. Several keys separated by '|' mean "any of".</summary>
    Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct = default);

    /// <summary>
    /// Synchronous check for views, from the set preloaded for this request by SiteContextMiddleware.
    /// Returns false when nothing has been loaded (never blocks on the database).
    /// </summary>
    bool Has(ClaimsPrincipal user, string permission);

    /// <summary>Preload (and cache for this request) the permissions of the signed-in user.</summary>
    Task PreloadAsync(ClaimsPrincipal user, CancellationToken ct = default);

    /// <summary>Call after changing role permissions or a user's roles.</summary>
    void InvalidateAll();
}

/// <summary>Read/write the permission matrix of a role (used by the Roles admin UI, module M4).</summary>
public interface IRolePermissionService
{
    Task<IReadOnlyList<RoleSummary>> GetRolesAsync(CancellationToken ct = default);
    Task<IReadOnlySet<string>> GetRolePermissionsAsync(string roleName, CancellationToken ct = default);

    /// <summary>Replaces the role's permission claims with <paramref name="permissionKeys"/> (unknown keys ignored). Refuses SuperAdmin.</summary>
    Task SetRolePermissionsAsync(string roleName, IEnumerable<string> permissionKeys, CancellationToken ct = default);

    Task<RoleOperationResult> CreateRoleAsync(string roleName, IEnumerable<string> permissionKeys, CancellationToken ct = default);
    Task<RoleOperationResult> RenameRoleAsync(string roleName, string newName, CancellationToken ct = default);
    /// <summary>Refuses SuperAdmin and roles that still have users assigned.</summary>
    Task<RoleOperationResult> DeleteRoleAsync(string roleName, CancellationToken ct = default);
}

public sealed record RoleSummary(string Id, string Name, bool IsProtected, bool IsSystem, int UserCount, int PermissionCount);

public sealed record RoleOperationResult(bool Success, string? Error = null)
{
    public static RoleOperationResult Ok() => new(true);
    public static RoleOperationResult Fail(string error) => new(false, error);
}
