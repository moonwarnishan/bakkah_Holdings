using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Roles;

/// <summary>
/// Versioned permission sync (gap G4). The set of catalog keys already synced is stored in settings together with
/// a catalog version and a ledger of "version|key" additions. At start-up only keys that are NEW since the last
/// sync are granted to system roles per <see cref="Permissions.DefaultRoleGrants"/>: a permission an admin removed
/// is never re-added, and custom roles are never modified (they are flagged for review instead).
/// </summary>
public sealed class PermissionCatalogSync : IPermissionCatalogReview
{
    public const string KeysSetting = "permissions.catalog.keys";
    public const string VersionSetting = "permissions.catalog.version";
    public const string LedgerSetting = "permissions.catalog.ledger";
    public const string ReviewedPrefix = "permissions.reviewed.";
    private const string GroupName = "permissions";

    private readonly ApplicationDbContext _db;

    public PermissionCatalogSync(ApplicationDbContext db) => _db = db;

    // ------------------------------------------------------------------ start-up sync

    /// <summary>True once a catalog snapshot has been recorded (the very first run only records a baseline).</summary>
    public static async Task<bool> HasBaselineAsync(ApplicationDbContext db, CancellationToken ct = default) =>
        await db.Settings.IgnoreQueryFilters().AnyAsync(s => s.Key == KeysSetting, ct);

    /// <summary>
    /// Grants permissions that are new since the last synced catalog to system roles (SuperAdmin is fully synced by
    /// the seeder; custom roles are never touched) and records the new snapshot. Returns the number of role claims
    /// added. Catalog and defaults can be injected for tests.
    /// </summary>
    public static async Task<int> SyncAsync(
        ApplicationDbContext db,
        IEnumerable<string>? catalogKeys = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? defaults = null,
        CancellationToken ct = default)
    {
        var catalog = (catalogKeys ?? Permissions.AllKeys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        defaults ??= Permissions.DefaultRoleGrants;

        var rows = await db.Settings.IgnoreQueryFilters()
            .Where(s => s.Key == KeysSetting || s.Key == VersionSetting || s.Key == LedgerSetting)
            .ToListAsync(ct);
        var keysRow = rows.FirstOrDefault(r => r.Key == KeysSetting);
        var versionRow = rows.FirstOrDefault(r => r.Key == VersionSetting);
        var ledgerRow = rows.FirstOrDefault(r => r.Key == LedgerSetting);

        if (keysRow == null)
        {
            // First run: baseline only. Existing roles keep exactly what they have.
            db.Settings.Add(new Setting { Key = KeysSetting, Value = Join(catalog), Group = GroupName });
            if (versionRow == null) db.Settings.Add(new Setting { Key = VersionSetting, Value = "1", Group = GroupName });
            await db.SaveChangesAsync(ct);
            return 0;
        }

        var known = Split(keysRow.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = catalog.Where(k => !known.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (added.Count == 0) return 0;

        var version = int.TryParse(versionRow?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v + 1 : 2;
        var versionText = version.ToString(CultureInfo.InvariantCulture);
        var addedSet = added.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var granted = 0;

        foreach (var (roleName, grants) in defaults)
        {
            if (RoleNames.IsProtected(roleName)) continue; // SuperAdmin bypasses checks and is synced by the seeder
            if (!RoleNames.SystemRoles.Contains(roleName, StringComparer.OrdinalIgnoreCase)) continue; // custom roles are only flagged for review
            var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == roleName, ct);
            if (role == null) continue;

            var toGrant = grants.Where(addedSet.Contains).ToList();
            if (toGrant.Count == 0) continue;

            var have = (await db.RoleClaims
                    .Where(c => c.RoleId == role.Id && c.ClaimType == RoleNames.PermissionClaimType && c.ClaimValue != null)
                    .Select(c => c.ClaimValue!)
                    .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var key in toGrant.Where(k => !have.Contains(k)))
            {
                db.RoleClaims.Add(new IdentityRoleClaim<string>
                {
                    RoleId = role.Id,
                    ClaimType = RoleNames.PermissionClaimType,
                    ClaimValue = key
                });
                granted++;
            }
        }

        // The snapshot keeps the union so a key that is removed and later re-added is not treated as new twice.
        known.UnionWith(catalog);
        keysRow.Value = Join(known);
        keysRow.UpdatedAt = DateTime.UtcNow;

        var ledger = Split(ledgerRow?.Value).ToList();
        ledger.AddRange(added.Select(k => versionText + "|" + k));
        if (ledgerRow == null) db.Settings.Add(new Setting { Key = LedgerSetting, Value = Join(ledger), Group = GroupName });
        else { ledgerRow.Value = Join(ledger); ledgerRow.UpdatedAt = DateTime.UtcNow; }

        if (versionRow == null) db.Settings.Add(new Setting { Key = VersionSetting, Value = versionText, Group = GroupName });
        else { versionRow.Value = versionText; versionRow.UpdatedAt = DateTime.UtcNow; }

        await db.SaveChangesAsync(ct);
        return granted;
    }

    // ------------------------------------------------------------------ review (custom roles)

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetPendingByRoleAsync(CancellationToken ct = default)
    {
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var settings = await LoadSettingsAsync(ct);
        var ledger = ParseLedger(settings.GetValueOrDefault(LedgerSetting));
        if (ledger.Count == 0) return result;

        var roles = await _db.Roles.AsNoTracking().ToListAsync(ct);
        var claims = await _db.RoleClaims.AsNoTracking()
            .Where(c => c.ClaimType == RoleNames.PermissionClaimType && c.ClaimValue != null)
            .Select(c => new { c.RoleId, Key = c.ClaimValue! })
            .ToListAsync(ct);
        var byRole = claims.GroupBy(c => c.RoleId)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase));

        foreach (var role in roles)
        {
            var name = role.Name ?? "";
            if (RoleNames.IsProtected(name) || RoleNames.SystemRoles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

            var reviewed = int.TryParse(settings.GetValueOrDefault(ReviewedPrefix + role.Id), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : 0;
            var held = byRole.GetValueOrDefault(role.Id) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pending = ledger.Where(l => l.Version > reviewed && Permissions.IsKnown(l.Key) && !held.Contains(l.Key))
                .Select(l => l.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (pending.Count > 0) result[name] = pending;
        }
        return result;
    }

    public async Task<IReadOnlyList<string>> GetPendingForRoleAsync(string roleName, CancellationToken ct = default)
    {
        var all = await GetPendingByRoleAsync(ct);
        return all.TryGetValue(roleName ?? "", out var list) ? list : Array.Empty<string>();
    }

    public async Task MarkReviewedAsync(string roleName, CancellationToken ct = default)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Name == roleName, ct);
        if (role == null) return;

        var settings = await LoadSettingsAsync(ct);
        var version = settings.GetValueOrDefault(VersionSetting) ?? "1";
        var key = ReviewedPrefix + role.Id;
        var row = await _db.Settings.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row == null) _db.Settings.Add(new Setting { Key = key, Value = version, Group = GroupName });
        else { row.Value = version; row.UpdatedAt = DateTime.UtcNow; }
        await _db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Dictionary<string, string?>> LoadSettingsAsync(CancellationToken ct) =>
        await _db.Settings.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.Key.StartsWith("permissions."))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

    private static List<(int Version, string Key)> ParseLedger(string? raw)
    {
        var list = new List<(int Version, string Key)>();
        foreach (var line in Split(raw))
        {
            var i = line.IndexOf('|');
            if (i > 0 && int.TryParse(line.AsSpan(0, i), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ver))
                list.Add((ver, line[(i + 1)..]));
        }
        return list;
    }

    private static IEnumerable<string> Split(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? Array.Empty<string>()
            : raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Join(IEnumerable<string> items) => string.Join('\n', items.OrderBy(x => x, StringComparer.Ordinal));
}
