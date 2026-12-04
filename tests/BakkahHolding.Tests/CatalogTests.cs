using BakkahHolding.Application.Navigation;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Tests;

public class PermissionCatalogTests
{
    [Fact]
    public void Keys_are_unique_and_lowercase_dotted()
    {
        var keys = Permissions.Definitions.Select(d => d.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(keys, k => Assert.Matches(@"^[a-z]+(\.[A-Za-z]+)+$", k));
    }

    [Fact]
    public void Every_permission_has_english_and_bangla_names_and_group()
    {
        Assert.All(Permissions.Definitions, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.NameEn), d.Key);
            Assert.False(string.IsNullOrWhiteSpace(d.NameBn), d.Key);
            Assert.False(string.IsNullOrWhiteSpace(d.GroupEn), d.Key);
            Assert.False(string.IsNullOrWhiteSpace(d.GroupBn), d.Key);
        });
    }

    [Fact]
    public void Constants_and_definitions_are_in_sync()
    {
        var consts = Permissions.ReflectConstKeys().ToHashSet();
        var defs = Permissions.Definitions.Select(d => d.Key).ToHashSet();
        Assert.Empty(consts.Except(defs));
        Assert.Empty(defs.Except(consts));
    }

    [Fact]
    public void Required_permission_families_exist()
    {
        string[] required =
        {
            "properties.view", "agents.view", "blogs.view", "pages.view", "faqs.view", "testimonials.view", "projects.view",
            "careers.view", "contacts.view", "consults.view", "newsletter.view", "campaigns.view", "users.view",
            "roles.view", "settings.branding", "settings.theme", "settings.contact", "settings.social", "settings.seo",
            "settings.localization", "settings.email", "settings.payment", "settings.menus", "team.view", "team.manage",
            "services.catalog", "services.requests", "services.assign", "services.handle",
            "payments.view", "payments.manage", "payments.bankTransfers", "payments.refund",
            "bookings.view", "bookings.manage", "installments.manage", "leases.view", "leases.manage", "rent.invoices",
            "audit.view", "dashboard.view", "user.dashboard"
        };
        Assert.All(required, k => Assert.True(Permissions.IsKnown(k), k));
    }

    [Fact]
    public void Default_role_grants_only_reference_known_keys_and_super_admin_has_all()
    {
        foreach (var (role, keys) in Permissions.DefaultRoleGrants)
            Assert.All(keys, k => Assert.True(Permissions.IsKnown(k), $"{role}: {k}"));

        Assert.Equal(Permissions.AllKeys.Count, Permissions.DefaultRoleGrants[RoleNames.SuperAdmin].Count);
        Assert.Contains(Permissions.Services.Handle, Permissions.DefaultRoleGrants[RoleNames.ServiceProvider]);
        Assert.DoesNotContain(Permissions.Roles.Manage, Permissions.DefaultRoleGrants[RoleNames.Accountant]);
    }

    [Fact]
    public void Super_admin_is_protected_and_legacy_alias_maps_to_it()
    {
        Assert.True(RoleNames.IsProtected("SuperAdmin"));
        Assert.True(RoleNames.IsProtected("superadmin"));
        Assert.False(RoleNames.IsProtected("Agent"));
        Assert.Equal(RoleNames.SuperAdmin, AppConstants.Roles.Admin);
    }
}

public class AdminMenuCatalogTests
{
    [Fact]
    public void Every_menu_item_uses_a_known_permission_and_group()
    {
        var groups = AdminMenuCatalog.Groups.Select(g => g.Key).ToHashSet();
        Assert.All(AdminMenuCatalog.Items, i =>
        {
            Assert.True(Permissions.IsKnown(i.Permission), $"{i.Key}: {i.Permission}");
            Assert.Contains(i.Group, groups);
            Assert.False(string.IsNullOrWhiteSpace(i.LabelBn), i.Key);
        });
    }

    [Fact]
    public void Menu_keys_are_unique()
    {
        var keys = AdminMenuCatalog.Items.Select(i => i.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Sidebar_is_filtered_by_permission()
    {
        var none = AdminMenuCatalog.For("Admin", _ => false);
        Assert.Empty(none);

        var onlyPayments = AdminMenuCatalog.For("Admin", p => p == Permissions.Payments.View);
        var items = onlyPayments.SelectMany(g => g.Items).Select(i => i.Key).ToList();
        Assert.Contains("payments", items);
        Assert.DoesNotContain("properties", items);

        Assert.Equal("/Admin/Payments", AdminMenuCatalog.Items.First(i => i.Key == "payments").Url);
        Assert.Equal("/Admin/SiteSettings/Theme", AdminMenuCatalog.Items.First(i => i.Key == "settings-theme").Url);
    }
}

public class SettingsDefaultsTests
{
    [Fact]
    public void Keys_are_unique_and_short_enough_for_the_column()
    {
        var keys = SettingsDefaults.All.Select(d => d.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.All(keys, k => Assert.True(k.Length <= 100, k));
    }

    [Fact]
    public void Money_rules_default_to_zero_or_empty()
    {
        Assert.Equal("0", SettingsDefaults.ValueOf(SettingKeys.Payment.DepositPercent));
        Assert.Equal("0", SettingsDefaults.ValueOf(SettingKeys.Payment.LateFeeFixed));
        Assert.Equal("0", SettingsDefaults.ValueOf(SettingKeys.Payment.LateFeePercent));
        Assert.Equal("0", SettingsDefaults.ValueOf(SettingKeys.Payment.GraceDays));
        Assert.Equal("", SettingsDefaults.ValueOf(SettingKeys.Payment.EmiTenures));
        Assert.Equal("", SettingsDefaults.ValueOf(SettingKeys.Payment.StorePasswordEncrypted));
        Assert.Equal("sandbox", SettingsDefaults.ValueOf(SettingKeys.Payment.Mode));
        Assert.Equal("500000", SettingsDefaults.ValueOf(SettingKeys.Payment.MaxGatewayAmount));
    }

    [Fact]
    public void Defaults_carry_bakkah_branding_in_both_languages()
    {
        Assert.Equal("Bakkah Holding Ltd", SettingsDefaults.ValueOf(SettingKeys.Branding.SiteNameEn));
        Assert.False(string.IsNullOrWhiteSpace(SettingsDefaults.ValueOf(SettingKeys.Branding.SiteNameBn)));
        Assert.Contains("Banani", SettingsDefaults.ValueOf(SettingKeys.Contact.AddressEn));
        Assert.Equal("info@bakkahholdings.com", SettingsDefaults.ValueOf(SettingKeys.Contact.Email));
        Assert.Equal("#E11D2E", SettingsDefaults.ValueOf(SettingKeys.Theme.Light("primary")));
        Assert.Equal("#B3121F", SettingsDefaults.ValueOf(SettingKeys.Theme.Light("primaryDark")));
    }

    [Fact]
    public void Every_bilingual_key_has_both_variants()
    {
        var keys = SettingsDefaults.All.Select(d => d.Key).ToHashSet();
        foreach (var k in keys.Where(k => k.EndsWith(".en")))
            Assert.Contains(k[..^3] + ".bn", keys);
        foreach (var k in keys.Where(k => k.EndsWith(".bn")))
            Assert.Contains(k[..^3] + ".en", keys);
    }

    [Fact]
    public void Only_the_store_password_is_secret()
    {
        var secret = SettingsDefaults.All.Where(d => SettingsDefaults.IsSecretKey(d.Key)).Select(d => d.Key).ToList();
        Assert.Equal(new[] { SettingKeys.Payment.StorePasswordEncrypted }, secret);
    }

    [Theory]
    [InlineData("#E11D2E", true)]
    [InlineData("#fff", true)]
    [InlineData("rgba(0,0,0,0.05)", true)]
    [InlineData("rgb(255 255 255 / 0.5)", true)]
    [InlineData("red; } body { display:none", false)]
    [InlineData("url(javascript:alert(1))", false)]
    [InlineData("#E11D2E;color:red", false)]
    [InlineData("", false)]
    public void Theme_colors_are_validated_against_css_injection(string value, bool expected)
    {
        Assert.Equal(expected, ThemeTokens.IsSafeColor(value));
    }

    [Fact]
    public void Font_family_allow_list_rejects_css_breakout()
    {
        Assert.True(ThemeTokens.IsSafeFontFamily("Poppins, system-ui, sans-serif"));
        Assert.False(ThemeTokens.IsSafeFontFamily("x}</style><script>"));
        Assert.False(ThemeTokens.IsSafeFontFamily("x;color:red"));
    }

    [Fact]
    public void Default_token_values_are_themselves_safe()
    {
        Assert.All(ThemeTokens.All, t =>
        {
            Assert.True(ThemeTokens.IsSafeColor(t.LightDefault), t.Name);
            Assert.True(ThemeTokens.IsSafeColor(t.DarkDefault), t.Name);
            Assert.StartsWith("--", t.CssVar);
        });
    }
}
