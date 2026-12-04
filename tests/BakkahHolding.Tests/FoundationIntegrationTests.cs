using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>Seeding, roles/permissions and settings against the real service graph (EF InMemory).</summary>
public class SeedingTests
{
    [Fact]
    public async Task Production_seed_creates_roles_permissions_admin_settings_menus_and_pages()
    {
        using var factory = new BakkahWebFactory();
        await factory.SeedAsync();

        using var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<ApplicationDbContext>();

        foreach (var name in RoleNames.SystemRoles)
            Assert.True(await roles.RoleExistsAsync(name), name);
        Assert.False(await roles.RoleExistsAsync(RoleNames.LegacyAdmin));

        // SuperAdmin holds every catalog permission
        var superAdmin = (await roles.FindByNameAsync(RoleNames.SuperAdmin))!;
        var superKeys = await db.RoleClaims.Where(c => c.RoleId == superAdmin.Id && c.ClaimType == "permission").Select(c => c.ClaimValue).ToListAsync();
        Assert.Equal(Permissions.AllKeys.Count, superKeys.Distinct().Count());

        // The User role has customer permissions only
        var userRole = (await roles.FindByNameAsync(RoleNames.User))!;
        var userKeys = await db.RoleClaims.Where(c => c.RoleId == userRole.Id && c.ClaimType == "permission").Select(c => c.ClaimValue!).ToListAsync();
        Assert.Contains(Permissions.Customer.Bookings, userKeys);
        Assert.All(userKeys, k => Assert.StartsWith("user.", k));

        // Super admin account
        var admin = await users.FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        Assert.NotNull(admin);
        Assert.True(await users.IsInRoleAsync(admin!, RoleNames.SuperAdmin));

        // Default settings
        // permission-sync bookkeeping rows (group "permissions") are not site defaults
        Assert.Equal(SettingsDefaults.All.Count, await db.Settings.CountAsync(s => !s.Key.StartsWith("permissions.")));

        // Menus
        Assert.True(await db.MenuItems.AnyAsync(m => m.Location == MenuLocation.Header));
        Assert.True(await db.MenuItems.AnyAsync(m => m.Location == MenuLocation.Footer && m.ParentId != null));

        // Legal pages exist in both languages
        var terms = await db.Pages.SingleAsync(p => p.Slug == "terms-of-services");
        Assert.False(string.IsNullOrWhiteSpace(terms.ContentBn));
        Assert.False(string.IsNullOrWhiteSpace(terms.TitleBn));

        // Production seed: price-free starter service catalog, no team, no demo properties
        Assert.True(await db.ServiceCategories.AnyAsync(c => c.Slug == "plumbing"));
        Assert.False(await db.ServiceItems.AnyAsync(i => i.Category!.Slug == "plumbing" && i.BasePrice != null));
        Assert.False(await db.TeamMembers.AnyAsync());
        Assert.False(await db.Properties.AnyAsync(p => p.Slug!.StartsWith("demo-")));
    }

    [Fact]
    public async Task Seed_is_idempotent()
    {
        using var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        int Count(IServiceProvider sp, out int claims, out int menus, out int settings)
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            claims = db.RoleClaims.Count();
            menus = db.MenuItems.Count();
            settings = db.Settings.Count();
            return db.Pages.Count() + db.PropertyTypes.Count();
        }

        using (var s1 = factory.Services.CreateScope())
        {
            var first = Count(s1.ServiceProvider, out var c1, out var m1, out var st1);
            await factory.SeedAsync();
            using var s2 = factory.Services.CreateScope();
            var second = Count(s2.ServiceProvider, out var c2, out var m2, out var st2);
            Assert.Equal((first, c1, m1, st1), (second, c2, m2, st2));
        }
    }

    [Fact]
    public async Task Demo_seed_only_runs_when_enabled_and_adds_team_services_and_properties()
    {
        using var demo = BakkahWebFactory.WithDemoSeed();
        await demo.SeedAsync();
        using var scope = demo.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.True(await db.TeamGroups.AnyAsync(g => g.Slug == "board-of-directors"));
        Assert.True(await db.ServiceCategories.AnyAsync());
        Assert.True(await db.Properties.AnyAsync(p => p.Slug!.StartsWith("demo-")));
    }

    [Fact]
    public async Task Legacy_admin_role_is_renamed_to_super_admin_and_members_keep_membership()
    {
        using var factory = new BakkahWebFactory();
        string userId;
        using (var scope = factory.Services.CreateScope())
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await roles.CreateAsync(new IdentityRole("Admin"));
            var u = new ApplicationUser { UserName = "legacy@bakkahholdings.test", Email = "legacy@bakkahholdings.test", FirstName = "L", LastName = "A" };
            Assert.True((await users.CreateAsync(u, "Legacy-Pass-123")).Succeeded);
            await users.AddToRoleAsync(u, "Admin");
            userId = u.Id;
        }

        await factory.SeedAsync();

        using var check = factory.Services.CreateScope();
        var roleMgr = check.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userMgr = check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.False(await roleMgr.RoleExistsAsync("Admin"));
        Assert.True(await roleMgr.RoleExistsAsync(RoleNames.SuperAdmin));
        var legacy = await userMgr.FindByIdAsync(userId);
        Assert.True(await userMgr.IsInRoleAsync(legacy!, RoleNames.SuperAdmin));
    }
}

public class PermissionAuthorizationTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public PermissionAuthorizationTests(BakkahWebFactory factory)
    {
        _factory = factory;
        _factory.SeedAsync().GetAwaiter().GetResult();
    }

    private static ClaimsPrincipal Principal(string userId, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId), new(ClaimTypes.Name, userId) };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private async Task<string> CreateUserInRoleAsync(IServiceProvider sp, string role)
    {
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var name = $"u{Guid.NewGuid():N}@bakkahholdings.test";
        var u = new ApplicationUser { UserName = name, Email = name, FirstName = "T", LastName = "U" };
        Assert.True((await users.CreateAsync(u, "Test-Pass-12345")).Succeeded);
        Assert.True((await users.AddToRoleAsync(u, role)).Succeeded);
        return u.Id;
    }

    [Fact]
    public async Task Role_permissions_grant_exactly_what_is_assigned_and_changes_take_effect()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var auth = sp.GetRequiredService<IAuthorizationService>();
        var rolePerms = sp.GetRequiredService<IRolePermissionService>();
        var perms = sp.GetRequiredService<IPermissionService>();

        var created = await rolePerms.CreateRoleAsync("Property Editor", new[] { Permissions.Properties.View, Permissions.Properties.Edit, "not.a.permission" });
        Assert.True(created.Success, created.Error);
        var userId = await CreateUserInRoleAsync(sp, "Property Editor");
        var principal = Principal(userId, "Property Editor");

        Assert.True((await auth.AuthorizeAsync(principal, null, "perm:" + Permissions.Properties.View)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(principal, null, "perm:" + Permissions.Properties.Edit)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(principal, null, "perm:" + Permissions.Properties.Delete)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(principal, null, "perm:" + Permissions.Roles.Manage)).Succeeded);
        // any-of
        Assert.True((await auth.AuthorizeAsync(principal, null, $"perm:{Permissions.Properties.Delete}|{Permissions.Properties.View}")).Succeeded);
        // unknown keys were not stored
        Assert.DoesNotContain("not.a.permission", await perms.GetUserPermissionsAsync(userId));

        // revoke: cache is invalidated and the next check fails
        await rolePerms.SetRolePermissionsAsync("Property Editor", new[] { Permissions.Properties.View });
        Assert.False((await auth.AuthorizeAsync(principal, null, "perm:" + Permissions.Properties.Edit)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(principal, null, "perm:" + Permissions.Properties.View)).Succeeded);
    }

    [Fact]
    public async Task Super_admin_bypasses_and_anonymous_is_denied()
    {
        using var scope = _factory.Services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var userId = await CreateUserInRoleAsync(scope.ServiceProvider, RoleNames.SuperAdmin);

        foreach (var key in Permissions.AllKeys)
            Assert.True((await auth.AuthorizeAsync(Principal(userId, RoleNames.SuperAdmin), null, "perm:" + key)).Succeeded, key);

        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        Assert.False((await auth.AuthorizeAsync(anonymous, null, "perm:" + Permissions.Dashboard.View)).Succeeded);
    }

    [Fact]
    public async Task Default_roles_cannot_reach_admin_screens()
    {
        using var scope = _factory.Services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var customer = await CreateUserInRoleAsync(scope.ServiceProvider, RoleNames.User);
        var accountant = await CreateUserInRoleAsync(scope.ServiceProvider, RoleNames.Accountant);
        var provider = await CreateUserInRoleAsync(scope.ServiceProvider, RoleNames.ServiceProvider);

        Assert.False((await auth.AuthorizeAsync(Principal(customer, RoleNames.User), null, "perm:" + Permissions.Dashboard.View)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(Principal(customer, RoleNames.User), null, "perm:" + Permissions.Customer.Bookings)).Succeeded);

        Assert.True((await auth.AuthorizeAsync(Principal(accountant, RoleNames.Accountant), null, "perm:" + Permissions.Payments.BankTransfers)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(Principal(accountant, RoleNames.Accountant), null, "perm:" + Permissions.Users.Delete)).Succeeded);

        Assert.True((await auth.AuthorizeAsync(Principal(provider, RoleNames.ServiceProvider), null, "perm:" + Permissions.Services.Handle)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(Principal(provider, RoleNames.ServiceProvider), null, "perm:" + Permissions.Services.Assign)).Succeeded);
    }

    [Fact]
    public async Task Super_admin_role_is_protected_from_edit_and_delete_and_roles_with_users_cannot_be_deleted()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var rolePerms = sp.GetRequiredService<IRolePermissionService>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => rolePerms.SetRolePermissionsAsync(RoleNames.SuperAdmin, Array.Empty<string>()));
        Assert.False((await rolePerms.DeleteRoleAsync(RoleNames.SuperAdmin)).Success);
        Assert.False((await rolePerms.RenameRoleAsync(RoleNames.SuperAdmin, "Boss")).Success);
        Assert.False((await rolePerms.DeleteRoleAsync(RoleNames.Agent)).Success); // system role

        Assert.True((await rolePerms.CreateRoleAsync("Temp Role", Array.Empty<string>())).Success);
        await CreateUserInRoleAsync(sp, "Temp Role");
        var del = await rolePerms.DeleteRoleAsync("Temp Role");
        Assert.False(del.Success);
        Assert.False((await rolePerms.CreateRoleAsync("Temp Role", Array.Empty<string>())).Success); // duplicate
    }
}

public class SiteSettingsTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public SiteSettingsTests(BakkahWebFactory factory)
    {
        _factory = factory;
        _factory.SeedAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task Defaults_are_served_and_saves_invalidate_the_cache()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        var model = await settings.GetAsync();
        Assert.Equal("Bakkah Holding Ltd", model.Branding.SiteName.En);
        Assert.Equal("৳", model.Currency.Symbol);
        Assert.Equal(DigitGrouping.LakhCrore, model.Currency.Grouping);
        Assert.Equal(0m, model.Payment.DepositPercent);
        Assert.Empty(model.Payment.EmiTenures);
        Assert.Equal(500000m, model.Payment.MaxGatewayAmount);

        await settings.SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Branding.SiteNameEn] = "Bakkah Test",
            [SettingKeys.Payment.EmiTenures] = "12, 6,12,24",
            [SettingKeys.Payment.ReminderDays] = "7,3,1",
            [SettingKeys.Payment.DepositPercent] = "10",
            ["totally.unknown.key"] = "ignored",
        });

        Assert.Equal("Bakkah Test", settings.Current.Branding.SiteName.En);
        Assert.Equal(new[] { 6, 12, 24 }, settings.Current.Payment.EmiTenures);
        Assert.Equal(new[] { 1, 3, 7 }, settings.Current.Payment.ReminderDays);
        Assert.Equal(10m, settings.Current.Payment.DepositPercent);

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Settings.AnyAsync(s => s.Key == "totally.unknown.key"));

        // restore for other tests in this fixture
        await settings.SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Branding.SiteNameEn] = "Bakkah Holding Ltd",
            [SettingKeys.Payment.EmiTenures] = "",
            [SettingKeys.Payment.ReminderDays] = "",
            [SettingKeys.Payment.DepositPercent] = "0",
        });
    }

    [Theory]
    [InlineData("theme.light.primary", "red;}body{display:none")]
    [InlineData("payment.depositPercent", "150")]
    [InlineData("payment.depositPercent", "abc")]
    [InlineData("payment.sslcommerz.mode", "production")]
    [InlineData("currency.grouping", "weird")]
    [InlineData("payment.emiTenures", "6,x")]
    public async Task Invalid_values_are_rejected(string key, string value)
    {
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await Assert.ThrowsAsync<ArgumentException>(() => settings.SaveAsync(new Dictionary<string, string?> { [key] = value }));
    }

    [Fact]
    public async Task Store_password_is_encrypted_never_exposed_and_cannot_be_saved_through_SaveAsync()
    {
        const string plain = "sandbox-secret-value-12345";
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await settings.SetSslCommerzStorePasswordAsync(plain);

        var row = await db.Settings.AsNoTracking().SingleAsync(s => s.Key == SettingKeys.Payment.StorePasswordEncrypted);
        Assert.False(string.IsNullOrEmpty(row.Value));
        Assert.DoesNotContain(plain, row.Value);
        Assert.Equal(plain, await settings.GetSslCommerzStorePasswordAsync());

        Assert.True(settings.Current.Payment.HasStorePassword);
        var group = await settings.GetGroupAsync(SettingKeys.Groups.Payment);
        Assert.Equal("", group[SettingKeys.Payment.StorePasswordEncrypted]);
        Assert.DoesNotContain(group.Values, v => v.Contains(plain));

        // SaveAsync ignores the secret key
        await settings.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Payment.StorePasswordEncrypted] = "hacked" });
        Assert.Equal(plain, await settings.GetSslCommerzStorePasswordAsync());

        // clearing
        await settings.SetSslCommerzStorePasswordAsync("");
        Assert.False(settings.Current.Payment.HasStorePassword);
        Assert.Null(await settings.GetSslCommerzStorePasswordAsync());
    }

    [Fact]
    public async Task Gateway_is_configured_only_when_enabled_with_id_and_password()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await settings.SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Payment.GatewayEnabled] = "true",
            [SettingKeys.Payment.StoreId] = "teststore001",
        });
        await settings.SetSslCommerzStorePasswordAsync("");
        Assert.False(settings.Current.Payment.GatewayConfigured);
        await settings.SetSslCommerzStorePasswordAsync("x-password");
        Assert.True(settings.Current.Payment.GatewayConfigured);
        Assert.Equal("sandbox", settings.Current.Payment.GatewayMode);

        await settings.SetSslCommerzStorePasswordAsync("");
        await settings.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Payment.GatewayEnabled] = "false", [SettingKeys.Payment.StoreId] = "" });
    }

    [Fact]
    public async Task Social_links_json_is_parsed_and_unsafe_urls_dropped()
    {
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await settings.SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Social.Links] = "[{\"key\":\"facebook\",\"url\":\"https://facebook.com/x\",\"labelEn\":\"Facebook\",\"labelBn\":\"ফেসবুক\"},{\"key\":\"bad\",\"url\":\"javascript:alert(1)\"}]"
        });
        var links = settings.Current.Social;
        Assert.Single(links);
        Assert.Equal("ফেসবুক", links[0].Label("bn"));
        await settings.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Social.Links] = "[]" });
    }
}

public class DataModelTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public DataModelTests(BakkahWebFactory factory) => _factory = factory;

    [Fact]
    public void Payment_model_has_unique_tran_id_and_decimal_precision()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var payment = db.Model.FindEntityType(typeof(Payment))!;
        Assert.Contains(payment.GetIndexes(), i => i.IsUnique && i.Properties.Single().Name == nameof(Payment.TranId));
        Assert.Equal(18, payment.FindProperty(nameof(Payment.Amount))!.GetPrecision());
        Assert.Equal(2, payment.FindProperty(nameof(Payment.Amount))!.GetScale());
        Assert.True(payment.FindProperty(nameof(Payment.RowVersion))!.IsConcurrencyToken);

        var invoice = db.Model.FindEntityType(typeof(RentInvoice))!;
        Assert.Contains(invoice.GetIndexes(), i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(new[] { "LeaseId", "PeriodStart" }));
    }

    [Fact]
    public void Every_decimal_money_column_in_new_entities_has_precision()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var types = new[]
        {
            typeof(Payment), typeof(PaymentLedgerEntry), typeof(PaymentRefund), typeof(BankTransferRecord), typeof(Booking),
            typeof(InstallmentPlan), typeof(Installment), typeof(Lease), typeof(RentInvoice), typeof(ServiceItem), typeof(ServiceRequest)
        };
        foreach (var t in types)
        {
            var entity = db.Model.FindEntityType(t)!;
            foreach (var p in entity.GetProperties().Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
                Assert.True(p.GetPrecision() != null, $"{t.Name}.{p.Name} has no explicit precision");
        }
    }

    [Fact]
    public async Task Property_status_supports_reserved_without_changing_existing_values()
    {
        Assert.Equal(0, (int)PropertyStatus.Available);
        Assert.Equal(1, (int)PropertyStatus.Sold);
        Assert.Equal(2, (int)PropertyStatus.Rented);
        Assert.Equal(3, (int)PropertyStatus.Pending);
        Assert.Equal(4, (int)PropertyStatus.Reserved);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Ledger_is_append_only()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var entry = new PaymentLedgerEntry { TranId = "T-1", EntryType = LedgerEntryType.Initiated, Amount = 10m };
        db.PaymentLedgerEntries.Add(entry);
        await db.SaveChangesAsync();

        entry.Note = "tamper";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        var again = await db.PaymentLedgerEntries.SingleAsync(e => e.TranId == "T-1");
        db.PaymentLedgerEntries.Remove(again);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
