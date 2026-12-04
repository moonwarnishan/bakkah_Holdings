using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services;

/// <summary>
/// Permission resolution from Identity role claims (type "permission"). SuperAdmin bypasses and holds every key.
/// Per-user results are cached for a short time and invalidated globally by <see cref="InvalidateAll"/>.
/// </summary>
public sealed class PermissionService : IPermissionService
{
    private const string ItemsKey = "Bakkah.Permissions.Loaded";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(2);
    private static CancellationTokenSource _resetToken = new();

    private readonly ApplicationDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly IHttpContextAccessor _http;

    public PermissionService(ApplicationDbContext db, IMemoryCache cache, IHttpContextAccessor http)
    {
        _db = db;
        _cache = cache;
        _http = http;
    }

    public static void InvalidateCache()
    {
        var old = Interlocked.Exchange(ref _resetToken, new CancellationTokenSource());
        old.Cancel();
        old.Dispose();
    }

    public void InvalidateAll() => InvalidateCache();

    public async Task<IReadOnlySet<string>> GetUserPermissionsAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(userId)) return new HashSet<string>();

        var cacheKey = "perm:user:" + userId;
        if (_cache.TryGetValue(cacheKey, out HashSet<string>? cached) && cached != null) return cached;

        var roles = await (from ur in _db.UserRoles
                           where ur.UserId == userId
                           join r in _db.Roles on ur.RoleId equals r.Id
                           select new { r.Id, r.Name }).ToListAsync(ct);

        HashSet<string> result;
        if (roles.Any(r => string.Equals(r.Name, RoleNames.SuperAdmin, StringComparison.OrdinalIgnoreCase)))
        {
            result = new HashSet<string>(Permissions.AllKeys, StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            var roleIds = roles.Select(r => r.Id).ToList();
            var keys = await _db.RoleClaims
                .Where(c => c.ClaimType == RoleNames.PermissionClaimType && roleIds.Contains(c.RoleId) && c.ClaimValue != null)
                .Select(c => c.ClaimValue!)
                .Distinct()
                .ToListAsync(ct);
            result = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        }

        var options = new MemoryCacheEntryOptions().SetAbsoluteExpiration(CacheDuration)
            .AddExpirationToken(new CancellationChangeToken(_resetToken.Token));
        _cache.Set(cacheKey, result, options);
        return result;
    }

    public async Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct = default)
    {
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(permission)) return false;
        if (user.IsInRole(RoleNames.SuperAdmin)) return true;

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId)) return false;

        var set = await GetUserPermissionsAsync(userId, ct);
        return AnyOf(set, permission);
    }

    public async Task PreloadAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        var ctx = _http.HttpContext;
        if (ctx == null || user.Identity?.IsAuthenticated != true) return;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId)) return;
        ctx.Items[ItemsKey] = await GetUserPermissionsAsync(userId, ct);
    }

    public bool Has(ClaimsPrincipal user, string permission)
    {
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(permission)) return false;
        if (user.IsInRole(RoleNames.SuperAdmin)) return true;
        var set = _http.HttpContext?.Items[ItemsKey] as HashSet<string>;
        return set != null && AnyOf(set, permission);
    }

    private static bool AnyOf(IReadOnlySet<string> set, string permission)
    {
        if (!permission.Contains('|')) return set.Contains(permission);
        foreach (var p in permission.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (set.Contains(p)) return true;
        return false;
    }
}

public sealed class RolePermissionService : IRolePermissionService
{
    private readonly ApplicationDbContext _db;
    private readonly RoleManager<IdentityRole> _roles;

    public RolePermissionService(ApplicationDbContext db, RoleManager<IdentityRole> roles)
    {
        _db = db;
        _roles = roles;
    }

    public async Task<IReadOnlyList<RoleSummary>> GetRolesAsync(CancellationToken ct = default)
    {
        var roles = await _db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
        var userCounts = await _db.UserRoles.GroupBy(ur => ur.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var permCounts = await _db.RoleClaims.Where(c => c.ClaimType == RoleNames.PermissionClaimType)
            .GroupBy(c => c.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return roles.Select(r => new RoleSummary(
            r.Id, r.Name ?? "", RoleNames.IsProtected(r.Name),
            RoleNames.SystemRoles.Contains(r.Name ?? "", StringComparer.OrdinalIgnoreCase),
            userCounts.GetValueOrDefault(r.Id), permCounts.GetValueOrDefault(r.Id))).ToList();
    }

    public async Task<IReadOnlySet<string>> GetRolePermissionsAsync(string roleName, CancellationToken ct = default)
    {
        var role = await _roles.FindByNameAsync(roleName);
        if (role == null) return new HashSet<string>();
        if (RoleNames.IsProtected(role.Name)) return new HashSet<string>(Permissions.AllKeys);
        var keys = await _db.RoleClaims.Where(c => c.RoleId == role.Id && c.ClaimType == RoleNames.PermissionClaimType && c.ClaimValue != null)
            .Select(c => c.ClaimValue!).ToListAsync(ct);
        return new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
    }

    public async Task SetRolePermissionsAsync(string roleName, IEnumerable<string> permissionKeys, CancellationToken ct = default)
    {
        var role = await _roles.FindByNameAsync(roleName) ?? throw new InvalidOperationException("Role not found.");
        if (RoleNames.IsProtected(role.Name)) throw new InvalidOperationException("The SuperAdmin role cannot be edited.");
        await ReplaceClaimsAsync(role.Id, permissionKeys, ct);
        PermissionService.InvalidateCache();
    }

    public async Task<RoleOperationResult> CreateRoleAsync(string roleName, IEnumerable<string> permissionKeys, CancellationToken ct = default)
    {
        roleName = (roleName ?? "").Trim();
        if (roleName.Length is < 2 or > 50) return RoleOperationResult.Fail("Role name must be 2-50 characters.");
        if (await _roles.RoleExistsAsync(roleName)) return RoleOperationResult.Fail("A role with this name already exists.");
        var role = new IdentityRole(roleName);
        var created = await _roles.CreateAsync(role);
        if (!created.Succeeded) return RoleOperationResult.Fail(string.Join(" ", created.Errors.Select(e => e.Description)));
        await ReplaceClaimsAsync(role.Id, permissionKeys, ct);
        PermissionService.InvalidateCache();
        return RoleOperationResult.Ok();
    }

    public async Task<RoleOperationResult> RenameRoleAsync(string roleName, string newName, CancellationToken ct = default)
    {
        var role = await _roles.FindByNameAsync(roleName);
        if (role == null) return RoleOperationResult.Fail("Role not found.");
        if (RoleNames.IsProtected(role.Name) || RoleNames.SystemRoles.Contains(role.Name ?? "", StringComparer.OrdinalIgnoreCase))
            return RoleOperationResult.Fail("System roles cannot be renamed.");
        newName = (newName ?? "").Trim();
        if (newName.Length is < 2 or > 50) return RoleOperationResult.Fail("Role name must be 2-50 characters.");
        var existing = await _roles.FindByNameAsync(newName);
        if (existing != null && existing.Id != role.Id) return RoleOperationResult.Fail("A role with this name already exists.");
        role.Name = newName;
        var result = await _roles.UpdateAsync(role);
        PermissionService.InvalidateCache();
        return result.Succeeded ? RoleOperationResult.Ok() : RoleOperationResult.Fail(string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    public async Task<RoleOperationResult> DeleteRoleAsync(string roleName, CancellationToken ct = default)
    {
        var role = await _roles.FindByNameAsync(roleName);
        if (role == null) return RoleOperationResult.Fail("Role not found.");
        if (RoleNames.IsProtected(role.Name) || RoleNames.SystemRoles.Contains(role.Name ?? "", StringComparer.OrdinalIgnoreCase))
            return RoleOperationResult.Fail("System roles cannot be deleted.");
        if (await _db.UserRoles.AnyAsync(ur => ur.RoleId == role.Id, ct))
            return RoleOperationResult.Fail("Remove all users from this role before deleting it.");
        var result = await _roles.DeleteAsync(role);
        PermissionService.InvalidateCache();
        return result.Succeeded ? RoleOperationResult.Ok() : RoleOperationResult.Fail(string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    private async Task ReplaceClaimsAsync(string roleId, IEnumerable<string> keys, CancellationToken ct)
    {
        var wanted = keys.Where(Permissions.IsKnown).Select(k => Permissions.Definitions.First(d => string.Equals(d.Key, k, StringComparison.OrdinalIgnoreCase)).Key)
            .Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var existing = await _db.RoleClaims.Where(c => c.RoleId == roleId && c.ClaimType == RoleNames.PermissionClaimType).ToListAsync(ct);

        foreach (var c in existing.Where(c => c.ClaimValue == null || !wanted.Contains(c.ClaimValue)))
            _db.RoleClaims.Remove(c);

        var have = existing.Where(c => c.ClaimValue != null).Select(c => c.ClaimValue!).ToHashSet(StringComparer.Ordinal);
        foreach (var key in wanted.Where(k => !have.Contains(k)))
            _db.RoleClaims.Add(new IdentityRoleClaim<string> { RoleId = roleId, ClaimType = RoleNames.PermissionClaimType, ClaimValue = key });

        await _db.SaveChangesAsync(ct);
    }
}
