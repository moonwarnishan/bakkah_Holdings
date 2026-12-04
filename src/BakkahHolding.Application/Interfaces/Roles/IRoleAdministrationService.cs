using System.Security.Claims;

namespace BakkahHolding.Application.Interfaces;

/// <summary>Audit action names written for role and permission changes (module M4).</summary>
public static class RoleAuditActions
{
    public const string RoleCreated = "RoleCreated";
    public const string RoleUpdated = "RoleUpdated";
    public const string RoleDeleted = "RoleDeleted";
    public const string UserRolesChanged = "UserRolesChanged";
    public const string UserDeactivated = "UserDeactivated";
    public const string UserReactivated = "UserReactivated";
    public const string ImpersonationDenied = "ImpersonationDenied";
}

public sealed record RoleDetail(
    string Id, string Name, bool IsProtected, bool IsSystem, int UserCount, IReadOnlySet<string> Permissions);

public sealed record RoleMember(string UserId, string Email, string FullName);

/// <summary>
/// What a user may do: the roles they hold and, for each permission key they hold, the roles that grant it.
/// </summary>
public sealed record EffectivePermissions(
    bool IsSuperAdmin, IReadOnlyList<string> Roles, IReadOnlyDictionary<string, IReadOnlyList<string>> GrantedBy);

/// <summary>
/// Role administration on top of <see cref="IRolePermissionService"/>: validation, privilege-escalation guards
/// (a non-SuperAdmin can never grant what they do not hold), audit entries and cache invalidation.
/// Error texts in <see cref="RoleOperationResult.Error"/> are localization keys ("roles.err.*") when produced here;
/// resolve them with ILocalizer (fall back to the raw text when the key does not exist).
/// </summary>
public interface IRoleAdministrationService
{
    Task<RoleDetail?> GetRoleAsync(string roleName, CancellationToken ct = default);

    Task<IReadOnlyList<RoleMember>> GetRoleMembersAsync(string roleName, int take = 50, CancellationToken ct = default);

    Task<RoleOperationResult> CreateRoleAsync(ClaimsPrincipal actor, string roleName, IEnumerable<string> permissionKeys, CancellationToken ct = default);

    /// <summary>Renames (non-system roles only) and replaces the permission set. Refuses SuperAdmin.</summary>
    Task<RoleOperationResult> UpdateRoleAsync(ClaimsPrincipal actor, string roleName, string newName, IEnumerable<string> permissionKeys, CancellationToken ct = default);

    Task<RoleOperationResult> DeleteRoleAsync(ClaimsPrincipal actor, string roleName, CancellationToken ct = default);

    Task<EffectivePermissions> GetEffectivePermissionsAsync(string userId, CancellationToken ct = default);

    /// <summary>True when the user is currently in the SuperAdmin role (database truth, not the cookie).</summary>
    Task<bool> IsSuperAdminAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Role names the actor may add to / remove from users: all roles for a SuperAdmin; otherwise only roles whose
    /// permissions are a subset of the actor's own (never SuperAdmin).
    /// </summary>
    Task<IReadOnlySet<string>> GetAssignableRoleNamesAsync(ClaimsPrincipal actor, CancellationToken ct = default);

    /// <summary>True when the target's permissions are all held by the actor (SuperAdmin: always; a SuperAdmin target needs a SuperAdmin actor).</summary>
    Task<bool> CanActOnUserAsync(ClaimsPrincipal actor, string targetUserId, CancellationToken ct = default);
}
