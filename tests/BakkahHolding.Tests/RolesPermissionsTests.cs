using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Tests;

/// <summary>Module M4: role administration, escalation guards, last Super Admin guard and effective permissions.</summary>
public class RolesPermissionsServiceTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public RolesPermissionsServiceTests(BakkahWebFactory factory)
    {
        _factory = factory;
        _factory.SeedAsync().GetAwaiter().GetResult();
    }

    private static ClaimsPrincipal Principal(ApplicationUser user) =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Email ?? user.Id)
        }, "test"));

    private static async Task<ApplicationUser> NewUserAsync(IServiceProvider sp, string email, bool active = true, params string[] roles)
    {
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "Test", LastName = "User", EmailConfirmed = true, IsActive = active };
        var created = await um.CreateAsync(user, "Test-Pass-123!");
        Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(e => e.Description)));
        foreach (var role in roles) Assert.True((await um.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    private static async Task<string> NewRoleAsync(IServiceProvider sp, string name, params string[] keys)
    {
        var result = await sp.GetRequiredService<IRolePermissionService>().CreateRoleAsync(name, keys);
        Assert.True(result.Success, result.Error);
        return name;
    }

    private static readonly string[] LimitedAdminKeys =
    {
        Permissions.Roles.View, Permissions.Roles.Manage, Permissions.Users.View,
        Permissions.Users.AssignRoles, Permissions.Properties.View
    };

    [Fact]
    public async Task Creating_a_role_stores_permissions_and_writes_an_audit_entry()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        var svc = sp.GetRequiredService<IRoleAdministrationService>();

        var result = await svc.CreateRoleAsync(Principal(admin!), "Content Editor", new[] { Permissions.Blogs.View, Permissions.Blogs.Edit, "not.a.permission" });

        Assert.True(result.Success, result.Error);
        var detail = await svc.GetRoleAsync("Content Editor");
        Assert.NotNull(detail);
        Assert.False(detail!.IsProtected);
        Assert.False(detail.IsSystem);
        Assert.Equal(new[] { Permissions.Blogs.Edit, Permissions.Blogs.View }, detail.Permissions.OrderBy(k => k).ToArray());

        var db = sp.GetRequiredService<ApplicationDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == RoleAuditActions.RoleCreated && a.EntityType == "Role"));
    }

    [Fact]
    public async Task Role_names_are_validated_and_unique()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        var svc = sp.GetRequiredService<IRoleAdministrationService>();
        var actor = Principal(admin!);

        Assert.Equal("roles.err.nameInvalid", (await svc.CreateRoleAsync(actor, "x", Array.Empty<string>())).Error);
        Assert.Equal("roles.err.nameInvalid", (await svc.CreateRoleAsync(actor, "bad|name", Array.Empty<string>())).Error);
        Assert.Equal("roles.err.nameReserved", (await svc.CreateRoleAsync(actor, "Admin", Array.Empty<string>())).Error);
        Assert.Equal("roles.err.nameExists", (await svc.CreateRoleAsync(actor, "agent", Array.Empty<string>())).Error);
    }

    [Fact]
    public async Task SuperAdmin_and_system_roles_are_protected_from_edit_rename_and_delete()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        var svc = sp.GetRequiredService<IRoleAdministrationService>();
        var actor = Principal(admin!);

        Assert.Equal("roles.err.protected", (await svc.UpdateRoleAsync(actor, RoleNames.SuperAdmin, RoleNames.SuperAdmin, new[] { Permissions.Blogs.View })).Error);
        Assert.Equal("roles.err.systemDelete", (await svc.DeleteRoleAsync(actor, RoleNames.SuperAdmin)).Error);
        Assert.Equal("roles.err.systemRename", (await svc.UpdateRoleAsync(actor, RoleNames.Accountant, "Bookkeeper", Permissions.DefaultRoleGrants[RoleNames.Accountant])).Error);
        Assert.Equal("roles.err.systemDelete", (await svc.DeleteRoleAsync(actor, RoleNames.Agent)).Error);
        Assert.True(await sp.GetRequiredService<RoleManager<IdentityRole>>().RoleExistsAsync(RoleNames.Accountant));
    }

    [Fact]
    public async Task A_role_that_still_has_users_cannot_be_deleted()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        var role = await NewRoleAsync(sp, "Temp Staff", Permissions.Faqs.View);
        await NewUserAsync(sp, "temp.staff@example.test", true, role);

        var svc = sp.GetRequiredService<IRoleAdministrationService>();
        Assert.Equal("roles.err.hasUsers", (await svc.DeleteRoleAsync(Principal(admin!), role)).Error);
    }

    [Fact]
    public async Task A_limited_admin_cannot_grant_permissions_they_do_not_hold()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var role = await NewRoleAsync(sp, "Limited Admin A", LimitedAdminKeys);
        var actorUser = await NewUserAsync(sp, "limited.a@example.test", true, role);
        var svc = sp.GetRequiredService<IRoleAdministrationService>();
        var actor = Principal(actorUser);

        var tooMuch = await svc.CreateRoleAsync(actor, "Payments Peek", new[] { Permissions.Payments.View });
        Assert.False(tooMuch.Success);
        Assert.Equal("roles.err.escalation", tooMuch.Error);

        var fine = await svc.CreateRoleAsync(actor, "Property Viewer", new[] { Permissions.Properties.View });
        Assert.True(fine.Success, fine.Error);

        // editing an existing role cannot add what the actor lacks either
        var escalate = await svc.UpdateRoleAsync(actor, "Property Viewer", "Property Viewer", new[] { Permissions.Properties.View, Permissions.Settings.Branding });
        Assert.Equal("roles.err.escalation", escalate.Error);
    }

    [Fact]
    public async Task A_limited_admin_can_only_assign_roles_within_their_own_permissions_and_never_SuperAdmin()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var role = await NewRoleAsync(sp, "Limited Admin B", LimitedAdminKeys);
        var small = await NewRoleAsync(sp, "Property Only B", Permissions.Properties.View);
        var actorUser = await NewUserAsync(sp, "limited.b@example.test", true, role);
        var target = await NewUserAsync(sp, "target.b@example.test", true, RoleNames.User);

        var roleAdmin = sp.GetRequiredService<IRoleAdministrationService>();
        var assignable = await roleAdmin.GetAssignableRoleNamesAsync(Principal(actorUser));
        Assert.Contains(small, assignable);
        Assert.DoesNotContain(RoleNames.SuperAdmin, assignable);
        Assert.DoesNotContain(RoleNames.Accountant, assignable);

        var users = sp.GetRequiredService<IUserManagementService>();

        var ok = await users.UpdateUserRolesAsync(target.Id, Principal(actorUser), new() { (small, true) });
        Assert.True(ok.Success, ok.Message);

        var grabSuper = await users.UpdateUserRolesAsync(target.Id, Principal(actorUser), new() { (RoleNames.SuperAdmin, true) });
        Assert.False(grabSuper.Success);
        Assert.Equal("roles.err.cannotAssign", grabSuper.Message);

        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.False(await um.IsInRoleAsync(target, RoleNames.SuperAdmin));
    }

    [Fact]
    public async Task Only_a_SuperAdmin_can_change_the_roles_of_a_SuperAdmin()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var role = await NewRoleAsync(sp, "Limited Admin C", LimitedAdminKeys);
        var actorUser = await NewUserAsync(sp, "limited.c@example.test", true, role);
        var admin = await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email);

        var result = await sp.GetRequiredService<IUserManagementService>()
            .UpdateUserRolesAsync(admin!.Id, Principal(actorUser), new() { (RoleNames.SuperAdmin, false) });

        Assert.False(result.Success);
        Assert.Equal("roles.err.cannotManageUser", result.Message);
    }

    [Fact]
    public async Task The_last_active_SuperAdmin_cannot_lose_the_role_or_be_deactivated()
    {
        // own database: other tests in this class create additional active SuperAdmins
        using var isolated = new BakkahWebFactory();
        await isolated.SeedAsync();
        using var scope = isolated.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await um.FindByEmailAsync(AppConstants.DefaultAdmin.Email))!;
        // a second SuperAdmin that is deactivated does not count as a spare administrator
        var sleeping = await NewUserAsync(sp, "sleeping.super@example.test", false, RoleNames.SuperAdmin);
        var users = sp.GetRequiredService<IUserManagementService>();

        var strip = await users.UpdateUserRolesAsync(admin.Id, Principal(sleeping), new() { (RoleNames.SuperAdmin, false) });
        Assert.False(strip.Success);
        Assert.Equal("roles.err.lastSuperAdmin", strip.Message);

        var deactivate = await users.DeactivateUserAsync(admin.Id, "test", Principal(sleeping));
        Assert.False(deactivate.Success);
        Assert.Equal("roles.err.lastSuperAdmin", deactivate.Message);

        Assert.True(await um.IsInRoleAsync(admin, RoleNames.SuperAdmin));
        Assert.True((await um.FindByIdAsync(admin.Id))!.IsActive);
    }

    [Fact]
    public async Task A_SuperAdmin_cannot_remove_their_own_SuperAdmin_role()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var other = await NewUserAsync(sp, "second.super@example.test", true, RoleNames.SuperAdmin);

        var result = await sp.GetRequiredService<IUserManagementService>()
            .UpdateUserRolesAsync(other.Id, Principal(other), new() { (RoleNames.SuperAdmin, false) });

        Assert.False(result.Success);
        Assert.Equal("roles.err.selfSuperAdmin", result.Message);
    }

    [Fact]
    public async Task Changing_a_users_roles_is_audited_and_effective_permissions_follow()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = (await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email))!;
        var target = await NewUserAsync(sp, "accountant.one@example.test", true, RoleNames.User);

        var result = await sp.GetRequiredService<IUserManagementService>()
            .UpdateUserRolesAsync(target.Id, Principal(admin), new() { (RoleNames.Accountant, true) });
        Assert.True(result.Success, result.Message);

        var effective = await sp.GetRequiredService<IRoleAdministrationService>().GetEffectivePermissionsAsync(target.Id);
        Assert.False(effective.IsSuperAdmin);
        Assert.Contains(RoleNames.Accountant, effective.Roles);
        Assert.Contains(RoleNames.User, effective.Roles);
        Assert.Equal(new[] { RoleNames.Accountant }, effective.GrantedBy[Permissions.Payments.BankTransfers].ToArray());
        Assert.Equal(new[] { RoleNames.User }, effective.GrantedBy[Permissions.Customer.Bookings].ToArray());
        Assert.False(effective.GrantedBy.ContainsKey(Permissions.Settings.Branding));

        var db = sp.GetRequiredService<ApplicationDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == RoleAuditActions.UserRolesChanged && a.EntityId == target.Id));

        // and the permission service sees the new role at once (cache invalidated)
        var perms = await sp.GetRequiredService<IPermissionService>().GetUserPermissionsAsync(target.Id);
        Assert.Contains(Permissions.Payments.View, perms);
    }

    [Fact]
    public async Task SuperAdmin_effective_permissions_cover_the_whole_catalog()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = (await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email))!;

        var effective = await sp.GetRequiredService<IRoleAdministrationService>().GetEffectivePermissionsAsync(admin.Id);

        Assert.True(effective.IsSuperAdmin);
        Assert.Equal(Permissions.AllKeys.Count, effective.GrantedBy.Count);
    }

    [Fact]
    public async Task Impersonation_is_permission_aware()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await um.FindByEmailAsync(AppConstants.DefaultAdmin.Email))!;
        var accountant = await NewUserAsync(sp, "acc.impersonation@example.test", true, RoleNames.Accountant);
        var customer = await NewUserAsync(sp, "cust.impersonation@example.test", true, RoleNames.User);
        var roleAdmin = sp.GetRequiredService<IRoleAdministrationService>();

        Assert.True(await roleAdmin.CanActOnUserAsync(Principal(admin), accountant.Id));
        Assert.True(await roleAdmin.CanActOnUserAsync(Principal(admin), customer.Id));
        // nobody below SuperAdmin may become a SuperAdmin
        Assert.False(await roleAdmin.CanActOnUserAsync(Principal(accountant), admin.Id));
        // the accountant does not hold the customer permissions (bookings, leases ...) so cannot become a customer
        Assert.False(await roleAdmin.CanActOnUserAsync(Principal(accountant), customer.Id));
    }

    [Fact]
    public async Task Role_permission_changes_apply_to_users_immediately()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = (await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email))!;
        var role = await NewRoleAsync(sp, "Faq Helper", Permissions.Faqs.View);
        var user = await NewUserAsync(sp, "faq.helper@example.test", true, role);
        var permissions = sp.GetRequiredService<IPermissionService>();
        var roleAdmin = sp.GetRequiredService<IRoleAdministrationService>();

        Assert.True(await permissions.HasPermissionAsync(Principal(user), Permissions.Faqs.View));
        Assert.False(await permissions.HasPermissionAsync(Principal(user), Permissions.Faqs.Manage));

        var update = await roleAdmin.UpdateRoleAsync(Principal(admin), role, role, new[] { Permissions.Faqs.View, Permissions.Faqs.Manage });
        Assert.True(update.Success, update.Error);
        Assert.True(await permissions.HasPermissionAsync(Principal(user), Permissions.Faqs.Manage));

        var revoke = await roleAdmin.UpdateRoleAsync(Principal(admin), role, role, new[] { Permissions.Faqs.View });
        Assert.True(revoke.Success, revoke.Error);
        Assert.False(await permissions.HasPermissionAsync(Principal(user), Permissions.Faqs.Manage));
    }

    [Fact]
    public async Task Seeded_role_defaults_are_sensible()
    {
        using var scope = _factory.Services.CreateScope();
        var rolePermissions = scope.ServiceProvider.GetRequiredService<IRolePermissionService>();

        var agent = await rolePermissions.GetRolePermissionsAsync(RoleNames.Agent);
        Assert.Contains(Permissions.Agent.Dashboard, agent);
        Assert.Contains(Permissions.Agent.Properties, agent);
        Assert.DoesNotContain(Permissions.Properties.Delete, agent);      // no site-wide listing control
        Assert.DoesNotContain(Permissions.Roles.Manage, agent);

        var user = await rolePermissions.GetRolePermissionsAsync(RoleNames.User);
        Assert.All(user, k => Assert.StartsWith("user.", k));

        var provider = await rolePermissions.GetRolePermissionsAsync(RoleNames.ServiceProvider);
        Assert.Contains(Permissions.Services.Handle, provider);
        Assert.DoesNotContain(Permissions.Services.Assign, provider);     // assigning is an admin task
        Assert.DoesNotContain(Permissions.Payments.View, provider);

        var accountant = await rolePermissions.GetRolePermissionsAsync(RoleNames.Accountant);
        Assert.Contains(Permissions.Payments.BankTransfers, accountant);
        Assert.DoesNotContain(Permissions.Settings.Payment, accountant);  // no gateway credentials
        Assert.DoesNotContain(Permissions.Users.AssignRoles, accountant);
    }
}

/// <summary>Direct URL access without the permission is refused (403), never silently allowed or 404.</summary>
public class DirectUrlAccessTests : IClassFixture<BakkahWebFactory>
{
    private readonly WebApplicationFactory<Program> _app;

    public DirectUrlAccessTests(BakkahWebFactory factory)
    {
        factory.SeedAsync().GetAwaiter().GetResult();
        _app = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddAuthentication(HeaderAuthHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(HeaderAuthHandler.Scheme, _ => { })));
    }

    private HttpClient Client(string? userId)
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (userId != null) client.DefaultRequestHeaders.Add("X-Test-User", userId);
        return client;
    }

    private static bool IsRefusal(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Forbidden
        || (response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
            && (response.Headers.Location?.OriginalString.Contains("access-denied", StringComparison.OrdinalIgnoreCase) ?? false));

    [Theory]
    [InlineData("/Admin/Roles")]
    [InlineData("/Admin/Roles/Create")]
    [InlineData("/Admin/Roles/Edit/Agent")]
    [InlineData("/Admin/Users")]
    [InlineData("/Admin/Users/Roles/anything")]
    [InlineData("/Admin/AuditLogs")]
    [InlineData("/Admin/Properties")]
    [InlineData("/Admin/Careers")]
    [InlineData("/Admin/Subscribers")]
    [InlineData("/Agent/Properties")]
    [InlineData("/User/MyPermissions")]
    public async Task A_signed_in_user_without_the_permission_is_refused(string url)
    {
        // "stranger" is not in the database, so holds no role and no permission
        var response = await Client("stranger-without-roles").GetAsync(url);
        Assert.True(IsRefusal(response), url + " returned " + (int)response.StatusCode);
    }

    [Theory]
    [InlineData("/Admin/Roles")]
    [InlineData("/Admin/Users")]
    [InlineData("/Admin/AuditLogs")]
    [InlineData("/User/MyPermissions")]
    public async Task Anonymous_visitors_are_sent_to_login(string url)
    {
        var response = await Client(null).GetAsync(url);
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.Unauthorized, url + " returned " + (int)response.StatusCode);
    }

    [Fact]
    public async Task Role_changes_cannot_be_posted_without_roles_manage()
    {
        var response = await Client("stranger-without-roles").PostAsync("/Admin/Roles/Delete/Agent", new FormUrlEncodedContent(new Dictionary<string, string>()));
        // the authorization filter runs before antiforgery validation
        Assert.True(IsRefusal(response), "returned " + (int)response.StatusCode);
    }

    [Fact]
    public async Task The_branded_403_page_is_served_with_status_403_to_a_signed_in_user()
    {
        var response = await Client("stranger-without-roles").GetAsync("/access-denied");
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("You do not have permission to visit this page", body);
        Assert.DoesNotContain("javascript:", body);
    }
}

/// <summary>Reflection checks that keep the permission migration from regressing.</summary>
public class RolesPermissionsPolicyTests
{
    private static readonly Assembly Web = typeof(Program).Assembly;

    private static IEnumerable<Type> Controllers() =>
        Web.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));

    private static IEnumerable<MethodInfo> Actions(Type t) =>
        t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.GetCustomAttributes<NonActionAttribute>().Any() && !m.IsSpecialName);

    [Theory]
    [InlineData("RolesController")]
    [InlineData("UsersController")]
    [InlineData("AuditLogsController")]
    [InlineData("MyPermissionsController")]
    public void M4_controllers_protect_every_action(string name)
    {
        var type = Controllers().Single(t => t.Name == name);
        var classLevel = type.GetCustomAttributes(true).Any(a => a is AuthorizeAttribute or AllowAnonymousAttribute);
        foreach (var action in Actions(type))
        {
            var actionLevel = action.GetCustomAttributes(true).Any(a => a is AuthorizeAttribute or AllowAnonymousAttribute);
            Assert.True(classLevel || actionLevel, $"{name}.{action.Name} has no [HasPermission]");
        }
    }

    [Fact]
    public void Every_state_changing_M4_action_requires_antiforgery_and_a_permission()
    {
        foreach (var name in new[] { "RolesController", "UsersController" })
        {
            var type = Controllers().Single(t => t.Name == name);
            foreach (var action in Actions(type).Where(a => a.GetCustomAttributes<HttpPostAttribute>().Any()))
            {
                Assert.True(action.GetCustomAttributes<ValidateAntiForgeryTokenAttribute>().Any(), $"{name}.{action.Name} lacks antiforgery");
                Assert.True(action.GetCustomAttributes<AuthorizeAttribute>(true).Any(), $"{name}.{action.Name} lacks authorization");
            }
        }
    }

    [Fact]
    public void Role_changes_need_roles_manage_and_role_viewing_roles_view()
    {
        var roles = Controllers().Single(t => t.Name == "RolesController");
        string[] Needed(string method, bool post) => Actions(roles)
            .Where(a => a.Name == method && a.GetCustomAttributes<HttpPostAttribute>().Any() == post)
            .SelectMany(a => a.GetCustomAttributes<HasPermissionAttribute>(true)).SelectMany(a => a.Permissions).ToArray();

        Assert.Equal(new[] { Permissions.Roles.View }, Needed("Index", false));
        Assert.Equal(new[] { Permissions.Roles.View }, Needed("Edit", false));
        Assert.Equal(new[] { Permissions.Roles.Manage }, Needed("Edit", true));
        Assert.Equal(new[] { Permissions.Roles.Manage }, Needed("Create", false));
        Assert.Equal(new[] { Permissions.Roles.Manage }, Needed("Create", true));
        Assert.Equal(new[] { Permissions.Roles.Manage }, Needed("Delete", true));
    }

    [Fact]
    public void No_controller_uses_role_based_authorization()
    {
        var offenders = Controllers().SelectMany(t =>
                t.GetCustomAttributes<AuthorizeAttribute>(true).Where(a => !string.IsNullOrEmpty(a.Roles)).Select(_ => t.Name)
                    .Concat(Actions(t).SelectMany(m => m.GetCustomAttributes<AuthorizeAttribute>(true)
                        .Where(a => !string.IsNullOrEmpty(a.Roles)).Select(_ => t.Name + "." + m.Name))))
            .Distinct().ToList();
        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("Areas.Admin", "AgentsController")]
    [InlineData("Areas.Admin", "AgentRequestsController")]
    [InlineData("Areas.Admin", "BlogsController")]
    [InlineData("Areas.Admin", "BlogTagsController")]
    [InlineData("Areas.Admin", "CampaignsController")]
    [InlineData("Areas.Admin", "CareersController")]
    [InlineData("Areas.Admin", "ConsultsController")]
    [InlineData("Areas.Admin", "ContactsController")]
    [InlineData("Areas.Admin", "EmailTemplatesController")]
    [InlineData("Areas.Admin", "FAQsController")]
    [InlineData("Areas.Admin", "FeaturedAreasController")]
    [InlineData("Areas.Admin", "LocationsController")]
    [InlineData("Areas.Admin", "ProjectsController")]
    [InlineData("Areas.Admin", "PromotionsController")]
    [InlineData("Areas.Admin", "PropertiesController")]
    [InlineData("Areas.Admin", "PropertyRequestsController")]
    [InlineData("Areas.Admin", "SubscribersController")]
    [InlineData("Areas.Admin", "TestimonialsController")]
    [InlineData("Areas.Agent", "InquiriesController")]
    [InlineData("Areas.Agent", "MessagesController")]
    [InlineData("Areas.Agent", "PropertiesController")]
    [InlineData("Areas.User", "AgentApplicationController")]
    [InlineData("Areas.User", "MessagesController")]
    [InlineData("Areas.User", "PropertiesController")]
    public void Migrated_back_office_controllers_have_a_class_level_permission(string areaNamespace, string name)
    {
        var type = Controllers().Single(t => t.Name == name && (t.Namespace ?? "").Contains(areaNamespace));
        Assert.NotEmpty(type.GetCustomAttributes<HasPermissionAttribute>(true));
        Assert.All(type.GetCustomAttributes<HasPermissionAttribute>(true).SelectMany(a => a.Permissions),
            k => Assert.True(Permissions.IsKnown(k), k));
    }

    [Fact]
    public void Admin_controllers_that_write_data_use_a_stronger_permission_than_view_on_their_write_actions()
    {
        var agents = Controllers().Single(t => t.Name == "AgentsController" && (t.Namespace ?? "").Contains("Areas.Admin"));
        var deleteKeys = Actions(agents).Where(a => a.Name == "Delete")
            .SelectMany(a => a.GetCustomAttributes<HasPermissionAttribute>(true)).SelectMany(a => a.Permissions).ToArray();
        Assert.Equal(new[] { Permissions.Agents.Delete }, deleteKeys);
    }

    [Fact]
    public void Role_translation_files_have_the_same_keys_in_english_and_bangla()
    {
        static HashSet<string> Keys(string lang)
        {
            var path = TestPaths.WebProject("Resources", "i18n", lang, "roles.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
        }

        var en = Keys("en");
        var bn = Keys("bn");
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(bn));
        Assert.Empty(bn.Except(en));
    }

    [Fact]
    public void Landing_pages_follow_permissions_not_role_names()
    {
        static IReadOnlySet<string> Set(params string[] keys) => new HashSet<string>(keys);

        Assert.Equal(AppConstants.Routes.AdminDashboard, LandingPages.For(Set(Permissions.Dashboard.View, Permissions.Customer.Dashboard)));
        Assert.Equal(AppConstants.Routes.AgentDashboard, LandingPages.For(Set(Permissions.Agent.Dashboard, Permissions.Customer.Dashboard)));
        Assert.Equal(AppConstants.Routes.UserDashboard, LandingPages.For(Set(Permissions.Customer.Dashboard)));
        Assert.Equal(AppConstants.Routes.Home, LandingPages.For(Set()));
        Assert.Equal("/Admin/Properties/Create", LandingPages.CreateListing(Set(Permissions.Properties.Create)));
        Assert.Equal("/Agent/Properties/Create", LandingPages.CreateListing(Set(Permissions.Agent.Properties)));
        Assert.Equal("/User/Properties/Create", LandingPages.CreateListing(Set()));
    }
}
