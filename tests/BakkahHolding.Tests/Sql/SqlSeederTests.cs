using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Tests.Sql;

/// <summary>The production seeder against a real SQL Server database created by the real migrations.</summary>
public class SqlSeederTests : IClassFixture<SqlAppFixture>
{
    private readonly SqlAppFixture _fx;

    public SqlSeederTests(SqlAppFixture fx) => _fx = fx;

    /// <summary>Row count of every mapped table except the audit trail (which grows with every save by design).</summary>
    private static async Task<SortedDictionary<string, long>> CountRowsAsync(ApplicationDbContext ctx)
    {
        var result = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var tables = ctx.Model.GetEntityTypes()
            .Select(e => (Table: e.GetTableName(), Schema: e.GetSchema() ?? "dbo"))
            .Where(t => t.Table != null && !t.Table.StartsWith("AuditLog", StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .ToList();
        foreach (var (table, schema) in tables)
        {
            var rows = await ctx.Database
                .SqlQueryRaw<long>($"SELECT COUNT_BIG(*) AS [Value] FROM [{schema}].[{table}]")
                .ToListAsync();
            result[$"{schema}.{table}"] = rows[0];
        }
        return result;
    }

    [SqlFact]
    public async Task Seeder_runs_on_a_real_database_and_creates_the_reference_data()
    {
        await _fx.SeedAsync();

        await using var ctx = _fx.NewContext();
        Assert.True(await ctx.Roles.CountAsync() >= RoleNames.SystemRoles.Length);
        Assert.True(await ctx.PropertyMainTypes.IgnoreQueryFilters().AnyAsync());
        Assert.True(await ctx.PropertyTypes.IgnoreQueryFilters().AnyAsync());
        Assert.True(await ctx.PropertyCategories.IgnoreQueryFilters().AnyAsync());
        Assert.True(await ctx.Pages.IgnoreQueryFilters().AnyAsync());
        Assert.True(await ctx.MenuItems.IgnoreQueryFilters().AnyAsync());
        Assert.True(await ctx.ServiceCategories.IgnoreQueryFilters().AnyAsync());
    }

    [SqlFact]
    public async Task Seeder_creates_the_system_roles_and_the_super_admin_account()
    {
        await _fx.SeedAsync();

        using var scope = _fx.Services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var name in RoleNames.SystemRoles)
            Assert.True(await roles.RoleExistsAsync(name), $"Role {name} was not seeded.");

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await users.FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        Assert.NotNull(admin);
        Assert.True(await users.IsInRoleAsync(admin!, RoleNames.SuperAdmin));
        Assert.True(await users.CheckPasswordAsync(admin!, SqlAppFixture.AdminPassword));
    }

    [SqlFact]
    public async Task Seeder_grants_permission_claims_to_roles()
    {
        await _fx.SeedAsync();

        await using var ctx = _fx.NewContext();
        var claims = await ctx.RoleClaims.AsNoTracking()
            .Where(c => c.ClaimType == RoleNames.PermissionClaimType)
            .Join(ctx.Roles, c => c.RoleId, r => r.Id, (c, r) => new { Role = r.Name!, Value = c.ClaimValue! })
            .ToListAsync();

        foreach (var (roleName, grants) in Permissions.DefaultRoleGrants)
        {
            var have = claims.Where(c => string.Equals(c.Role, roleName, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
            var missing = grants.Where(g => !have.Contains(g)).ToList();
            Assert.True(missing.Count == 0, $"Role {roleName} is missing permission claims: {string.Join(", ", missing)}");
        }

        // SuperAdmin holds every known permission; nobody holds an unknown key.
        var superAdmin = claims.Where(c => c.Role == RoleNames.SuperAdmin).Select(c => c.Value).ToHashSet();
        Assert.True(Permissions.AllKeys.All(superAdmin.Contains));
        Assert.All(claims, c => Assert.True(Permissions.IsKnown(c.Value), $"Unknown permission claim {c.Value} on {c.Role}."));
        Assert.Equal(claims.Count, claims.Select(c => (c.Role, c.Value)).Distinct().Count()); // no duplicate grants
    }

    [SqlFact]
    public async Task Seeder_is_idempotent()
    {
        await _fx.SeedAsync();
        await using var before = _fx.NewContext();
        var firstRun = await CountRowsAsync(before);

        await _fx.SeedAsync();
        await _fx.SeedAsync();

        await using var after = _fx.NewContext();
        var thirdRun = await CountRowsAsync(after);

        Assert.Equal(firstRun, thirdRun);
        Assert.Equal(1, await after.Users.CountAsync(u => u.Email == AppConstants.DefaultAdmin.Email));
    }

    [SqlFact]
    public async Task Seeder_does_not_overwrite_an_admin_edited_role_matrix()
    {
        await _fx.SeedAsync();

        string roleId;
        await using (var ctx = _fx.NewContext())
        {
            roleId = (await ctx.Roles.SingleAsync(r => r.Name == RoleNames.Accountant)).Id;
            var removed = await ctx.RoleClaims.Where(c => c.RoleId == roleId && c.ClaimValue == Permissions.Payments.BankTransfers).ToListAsync();
            Assert.NotEmpty(removed);
            ctx.RoleClaims.RemoveRange(removed);
            await ctx.SaveChangesAsync();
        }

        await _fx.SeedAsync();

        await using var check = _fx.NewContext();
        var regranted = await check.RoleClaims.AnyAsync(c => c.RoleId == roleId && c.ClaimValue == Permissions.Payments.BankTransfers);

        // Put the default back so tests sharing this database do not depend on execution order.
        if (!regranted)
        {
            check.RoleClaims.Add(new IdentityRoleClaim<string>
            {
                RoleId = roleId,
                ClaimType = RoleNames.PermissionClaimType,
                ClaimValue = Permissions.Payments.BankTransfers,
            });
            await check.SaveChangesAsync();
        }

        Assert.False(regranted, "A re-seed re-granted a permission an admin had removed from a non-SuperAdmin role.");
    }
}
