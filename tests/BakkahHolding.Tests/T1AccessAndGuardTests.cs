using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Tests;

/// <summary>Signs in as the user in X-T1-User with the comma separated roles in X-T1-Roles (tests only).</summary>
public sealed class T1HeaderAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string Scheme = "T1Header";

    public T1HeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-T1-User", out var user) || string.IsNullOrWhiteSpace(user))
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.ToString()),
            new(ClaimTypes.Name, user.ToString())
        };
        var roles = Request.Headers["X-T1-Roles"].ToString();
        foreach (var role in roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            claims.Add(new Claim(ClaimTypes.Role, role));

        var identity = new ClaimsIdentity(claims, Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
    }
}

/// <summary>T1: unauthenticated users go to login; signed-in users without the permission get 403, never 404.</summary>
public class T1AccessControlTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _baseFactory;
    private readonly WebApplicationFactory<Program> _headerFactory;

    public T1AccessControlTests(BakkahWebFactory factory)
    {
        factory.SeedAsync().GetAwaiter().GetResult();
        _baseFactory = factory;
        _headerFactory = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddAuthentication(T1HeaderAuthHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, T1HeaderAuthHandler>(T1HeaderAuthHandler.Scheme, _ => { })));
    }

    private static readonly WebApplicationFactoryClientOptions NoRedirect = new() { AllowAutoRedirect = false };

    private HttpClient HeaderClient(string user, string roles = "")
    {
        var client = _headerFactory.CreateClient(NoRedirect);
        client.DefaultRequestHeaders.Add("X-T1-User", user);
        if (roles.Length > 0) client.DefaultRequestHeaders.Add("X-T1-Roles", roles);
        return client;
    }

    [Fact]
    public void Application_cookie_points_login_and_access_denied_at_the_right_pages()
    {
        var options = _baseFactory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);

        Assert.Equal("/access-denied", options.AccessDeniedPath.Value);
        Assert.Contains("login", options.LoginPath.Value, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/Admin/Users")]
    [InlineData("/Admin/Dashboard")]
    public async Task Anonymous_visitors_are_redirected_to_login_not_403_or_404(string path)
    {
        var response = await _baseFactory.CreateClient(NoRedirect).GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("login", response.Headers.Location!.OriginalString, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Anonymous_visitor_on_the_access_denied_page_is_sent_to_login()
    {
        var response = await _baseFactory.CreateClient(NoRedirect).GetAsync("/access-denied");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("login", response.Headers.Location!.OriginalString, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Signed_in_user_without_the_permission_gets_403_never_404()
    {
        var response = await HeaderClient("t1-customer", "User").GetAsync("/Admin/Users");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Signed_in_user_with_a_role_that_lacks_the_key_is_still_forbidden()
    {
        using var scope = _baseFactory.Services.CreateScope();
        var created = await scope.ServiceProvider.GetRequiredService<IRolePermissionService>()
            .CreateRoleAsync("T1NoUsers", new[] { Permissions.Properties.View });
        Assert.True(created.Success, created.Error);
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = "t1nousers@example.test", Email = "t1nousers@example.test", FirstName = "T", LastName = "One", EmailConfirmed = true, IsActive = true };
        Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
        Assert.True((await um.AddToRoleAsync(user, "T1NoUsers")).Succeeded);

        var response = await HeaderClient(user.Id, "T1NoUsers").GetAsync("/Admin/Users");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Signed_in_user_holding_the_permission_is_let_through()
    {
        using var scope = _baseFactory.Services.CreateScope();
        var created = await scope.ServiceProvider.GetRequiredService<IRolePermissionService>()
            .CreateRoleAsync("T1UsersViewer", new[] { Permissions.Users.View });
        Assert.True(created.Success, created.Error);
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = "t1uv@example.test", Email = "t1uv@example.test", FirstName = "T", LastName = "One", EmailConfirmed = true, IsActive = true };
        Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
        Assert.True((await um.AddToRoleAsync(user, "T1UsersViewer")).Succeeded);

        var response = await HeaderClient(user.Id, "T1UsersViewer").GetAsync("/Admin/Users");
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Super_admin_passes_without_any_explicit_grant()
    {
        var response = await HeaderClient("t1-super", RoleNames.SuperAdmin).GetAsync("/Admin/Users");
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Access_denied_page_for_a_signed_in_user_is_a_real_403_with_the_branded_message()
    {
        var response = await HeaderClient("t1-customer", "User").GetAsync("/access-denied");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("You do not have permission to visit this page", body);
    }

    [Fact]
    public async Task Access_denied_page_does_not_echo_an_external_return_url()
    {
        var response = await HeaderClient("t1-customer", "User")
            .GetAsync("/access-denied?returnUrl=" + Uri.EscapeDataString("https://evil.example/x"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("evil.example", body);
    }

    /// <summary>Rule: every action in the Admin, User and Agent areas is explicitly protected or explicitly anonymous.</summary>
    [Fact]
    public void Every_area_action_declares_its_authorization()
    {
        var web = typeof(HasPermissionAttribute).Assembly;
        var unprotected = new List<string>();

        var controllers = web.GetTypes().Where(t =>
            t.IsClass && !t.IsAbstract && typeof(Controller).IsAssignableFrom(t) && t.Namespace != null &&
            (t.Namespace.Contains(".Areas.Admin.") || t.Namespace.Contains(".Areas.User.") || t.Namespace.Contains(".Areas.Agent.")));

        foreach (var type in controllers)
        {
            var classProtected = type.GetCustomAttributes<AuthorizeAttribute>(true).Any();
            var classAnonymous = type.GetCustomAttributes<AllowAnonymousAttribute>(true).Any();

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (method.GetCustomAttribute<NonActionAttribute>() != null || method.IsSpecialName) continue;
                var returnsResult = typeof(IActionResult).IsAssignableFrom(method.ReturnType)
                    || (method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
                        && typeof(IActionResult).IsAssignableFrom(method.ReturnType.GetGenericArguments()[0]));
                if (!returnsResult) continue;

                var ok = classProtected || classAnonymous
                    || method.GetCustomAttributes<AuthorizeAttribute>(true).Any()
                    || method.GetCustomAttributes<AllowAnonymousAttribute>(true).Any();
                if (!ok) unprotected.Add(type.Name + "." + method.Name);
            }
        }

        Assert.True(unprotected.Count == 0, "Actions without [HasPermission]/[Authorize]/[AllowAnonymous]: " + string.Join(", ", unprotected));
    }

    [Fact]
    public void No_area_controller_still_uses_the_legacy_Admin_role_string()
    {
        var web = typeof(HasPermissionAttribute).Assembly;
        var offenders = web.GetTypes()
            .Where(t => typeof(Controller).IsAssignableFrom(t))
            .SelectMany(t => t.GetCustomAttributes<AuthorizeAttribute>(true).Select(a => (t, a))
                .Concat(t.GetMethods().SelectMany(m => m.GetCustomAttributes<AuthorizeAttribute>(true).Select(a => (t, a)))))
            .Where(x => !string.IsNullOrEmpty(x.a.Roles) && x.a.Roles!.Split(',').Any(r => r.Trim() == RoleNames.LegacyAdmin))
            .Select(x => x.t.Name)
            .Distinct()
            .ToList();

        Assert.True(offenders.Count == 0, "Controllers authorizing the legacy 'Admin' role: " + string.Join(", ", offenders));
    }
}

/// <summary>T1: the last active Super Admin can never be removed, deactivated or demoted.</summary>
public class T1LastSuperAdminTests
{
    private const string SeededAdminEmail = "admin@bakkahholdings.com";

    private static ClaimsPrincipal Principal(ApplicationUser user) =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Email ?? user.Id)
        }, "test"));

    private static async Task<ApplicationUser> NewUserAsync(IServiceProvider sp, string email, bool active, params string[] roles)
    {
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "T", LastName = "One", EmailConfirmed = true, IsActive = active };
        var created = await um.CreateAsync(user, "Test-Pass-123!");
        Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(e => e.Description)));
        foreach (var role in roles) Assert.True((await um.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    private static async Task<(BakkahWebFactory Factory, IServiceScope Scope)> StartAsync()
    {
        var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        return (factory, factory.Services.CreateScope());
    }

    private static async Task<bool> IsSuperAsync(IServiceProvider sp, string userId)
    {
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await um.FindByIdAsync(userId);
        return user != null && await um.IsInRoleAsync(user, RoleNames.SuperAdmin);
    }

    [Fact]
    public async Task A_second_active_super_admin_makes_demotion_and_deactivation_legal_but_the_last_one_is_protected()
    {
        var (factory, scope) = await StartAsync();
        using var _f = factory; using var _s = scope;
        var sp = scope.ServiceProvider;
        var users = sp.GetRequiredService<IUserManagementService>();
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var seeded = (await um.FindByEmailAsync(SeededAdminEmail))!;
        var second = await NewUserAsync(sp, "t1.second.super@example.test", true, RoleNames.SuperAdmin);

        // two active super admins: the second may demote the first
        var demote = await users.UpdateUserRolesAsync(seeded.Id, Principal(second), new() { (RoleNames.SuperAdmin, false) });
        Assert.True(demote.Success, demote.Message);
        Assert.False(await IsSuperAsync(sp, seeded.Id));

        // now `second` is the last one: nobody can remove or deactivate it, itself included
        var self = await users.UpdateUserRolesAsync(second.Id, Principal(second), new() { (RoleNames.SuperAdmin, false) });
        Assert.False(self.Success);
        var deactivate = await users.DeactivateUserAsync(second.Id, "t1", Principal(second));
        Assert.False(deactivate.Success);

        Assert.True(await IsSuperAsync(sp, second.Id));
        Assert.True((await um.FindByIdAsync(second.Id))!.IsActive);
    }

    [Fact]
    public async Task An_inactive_super_admin_does_not_count_as_a_spare()
    {
        var (factory, scope) = await StartAsync();
        using var _f = factory; using var _s = scope;
        var sp = scope.ServiceProvider;
        var users = sp.GetRequiredService<IUserManagementService>();
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var seeded = (await um.FindByEmailAsync(SeededAdminEmail))!;
        var sleeping = await NewUserAsync(sp, "t1.sleeping.super@example.test", false, RoleNames.SuperAdmin);

        var strip = await users.UpdateUserRolesAsync(seeded.Id, Principal(sleeping), new() { (RoleNames.SuperAdmin, false) });
        Assert.False(strip.Success);
        Assert.Equal("roles.err.lastSuperAdmin", strip.Message);

        var deactivate = await users.DeactivateUserAsync(seeded.Id, "t1", Principal(sleeping));
        Assert.False(deactivate.Success);
        Assert.Equal("roles.err.lastSuperAdmin", deactivate.Message);

        Assert.True(await IsSuperAsync(sp, seeded.Id));
        Assert.True((await um.FindByIdAsync(seeded.Id))!.IsActive);
    }

    [Fact]
    public async Task A_non_super_admin_cannot_touch_the_super_admin_even_with_role_management_rights()
    {
        var (factory, scope) = await StartAsync();
        using var _f = factory; using var _s = scope;
        var sp = scope.ServiceProvider;
        var roles = sp.GetRequiredService<IRolePermissionService>();
        var created = await roles.CreateRoleAsync("T1Manager", new[]
        {
            Permissions.Roles.View, Permissions.Roles.Manage, Permissions.Users.View, Permissions.Users.AssignRoles
        });
        Assert.True(created.Success, created.Error);
        var manager = await NewUserAsync(sp, "t1.manager@example.test", true, "T1Manager");
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var seeded = (await um.FindByEmailAsync(SeededAdminEmail))!;
        var users = sp.GetRequiredService<IUserManagementService>();

        Assert.False((await users.UpdateUserRolesAsync(seeded.Id, Principal(manager), new() { (RoleNames.SuperAdmin, false) })).Success);
        Assert.False((await users.DeactivateUserAsync(seeded.Id, "t1", Principal(manager))).Success);
        // and cannot hand the SuperAdmin role to themselves
        Assert.False((await users.UpdateUserRolesAsync(manager.Id, Principal(manager), new() { (RoleNames.SuperAdmin, true) })).Success);

        Assert.True(await IsSuperAsync(sp, seeded.Id));
        Assert.False(await IsSuperAsync(sp, manager.Id));
    }

    [Fact]
    public async Task The_super_admin_role_itself_cannot_be_edited_renamed_or_deleted()
    {
        var (factory, scope) = await StartAsync();
        using var _f = factory; using var _s = scope;
        var roles = scope.ServiceProvider.GetRequiredService<IRolePermissionService>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roles.SetRolePermissionsAsync(RoleNames.SuperAdmin, Array.Empty<string>()));
        Assert.False((await roles.RenameRoleAsync(RoleNames.SuperAdmin, "Boss")).Success);
        Assert.False((await roles.DeleteRoleAsync(RoleNames.SuperAdmin)).Success);
        Assert.Equal(Permissions.AllKeys.Count, (await roles.GetRolePermissionsAsync(RoleNames.SuperAdmin)).Count);
    }
}
