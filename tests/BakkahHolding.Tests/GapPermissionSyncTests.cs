using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Roles;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>Gap G4: versioned permission sync (new permissions granted once to system roles, custom roles flagged).</summary>
public class GapPermissionSyncTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public GapPermissionSyncTests(BakkahWebFactory factory)
    {
        _factory = factory;
        _factory.SeedAsync().GetAwaiter().GetResult();
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> AccountantRefundDefaults() =>
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [RoleNames.Accountant] = new[] { Permissions.Payments.Refund }
        };

    private static async Task<bool> HasClaimAsync(ApplicationDbContext db, string roleName, string key)
    {
        var role = await db.Roles.FirstAsync(r => r.Name == roleName);
        return await db.RoleClaims.AnyAsync(c => c.RoleId == role.Id
            && c.ClaimType == RoleNames.PermissionClaimType && c.ClaimValue == key);
    }

    [Fact]
    public async Task Seed_records_catalog_baseline_and_version()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        Assert.True(await PermissionCatalogSync.HasBaselineAsync(db));
        var version = await db.Settings.FirstAsync(s => s.Key == PermissionCatalogSync.VersionSetting);
        Assert.False(string.IsNullOrWhiteSpace(version.Value));
    }

    [Fact]
    public async Task New_permission_is_granted_once_to_system_role_and_never_re_added_after_removal()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ApplicationDbContext>();

        // Simulate "Payments.Refund is new": drop it from the synced snapshot.
        var snapshot = await db.Settings.FirstAsync(s => s.Key == PermissionCatalogSync.KeysSetting);
        snapshot.Value = string.Join('\n', (snapshot.Value ?? "").Split('\n').Where(k => k != Permissions.Payments.Refund));
        await db.SaveChangesAsync();
        Assert.False(await HasClaimAsync(db, RoleNames.Accountant, Permissions.Payments.Refund));

        var granted = await PermissionCatalogSync.SyncAsync(db, defaults: AccountantRefundDefaults());
        Assert.Equal(1, granted);
        Assert.True(await HasClaimAsync(db, RoleNames.Accountant, Permissions.Payments.Refund));

        // The admin deliberately removes it again.
        var role = await db.Roles.FirstAsync(r => r.Name == RoleNames.Accountant);
        var claim = await db.RoleClaims.FirstAsync(c => c.RoleId == role.Id && c.ClaimValue == Permissions.Payments.Refund);
        db.RoleClaims.Remove(claim);
        await db.SaveChangesAsync();

        Assert.Equal(0, await PermissionCatalogSync.SyncAsync(db, defaults: AccountantRefundDefaults()));
        Assert.False(await HasClaimAsync(db, RoleNames.Accountant, Permissions.Payments.Refund));

        // A full re-seed (every start-up) must not bring it back either.
        await _factory.SeedAsync();
        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await HasClaimAsync(db2, RoleNames.Accountant, Permissions.Payments.Refund));
    }

    [Fact]
    public async Task Custom_roles_are_untouched_but_flagged_for_review_until_marked_reviewed()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ApplicationDbContext>();

        var create = await sp.GetRequiredService<IRolePermissionService>()
            .CreateRoleAsync("G4-Custom", new[] { Permissions.Dashboard.View });
        Assert.True(create.Success, create.Error);

        var snapshot = await db.Settings.FirstAsync(s => s.Key == PermissionCatalogSync.KeysSetting);
        snapshot.Value = string.Join('\n', (snapshot.Value ?? "").Split('\n').Where(k => k != Permissions.Payments.Refund));
        await db.SaveChangesAsync();

        // Even a default mapping that names the custom role must not grant to it.
        var defaults = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["G4-Custom"] = new[] { Permissions.Payments.Refund }
        };
        Assert.Equal(0, await PermissionCatalogSync.SyncAsync(db, defaults: defaults));
        Assert.False(await HasClaimAsync(db, "G4-Custom", Permissions.Payments.Refund));

        var review = sp.GetRequiredService<IPermissionCatalogReview>();
        var pending = await review.GetPendingForRoleAsync("G4-Custom");
        Assert.Contains(Permissions.Payments.Refund, pending);
        Assert.Empty(await review.GetPendingForRoleAsync(RoleNames.Accountant)); // system roles are never flagged
        Assert.Empty(await review.GetPendingForRoleAsync(RoleNames.SuperAdmin));

        await review.MarkReviewedAsync("G4-Custom");
        Assert.Empty(await review.GetPendingForRoleAsync("G4-Custom"));
    }

    [Fact]
    public void Default_grants_only_reference_known_catalog_keys()
    {
        foreach (var (_, grants) in Permissions.DefaultRoleGrants)
            foreach (var key in grants) Assert.True(Permissions.IsKnown(key), key);
    }
}
