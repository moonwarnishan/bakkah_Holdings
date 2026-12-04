using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.TagHelpers;

namespace BakkahHolding.Tests;

/// <summary>T1: permission handler, dynamic policy provider, HasPermission attribute and tag helper.</summary>
public class T1PermissionUnitTests
{
    /// <summary>Deterministic stand-in for the real service (same any-of and super admin rules).</summary>
    private sealed class FakePermissions : IPermissionService
    {
        private readonly HashSet<string> _keys;
        public FakePermissions(params string[] keys) => _keys = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlySet<string>> GetUserPermissionsAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<string>>(_keys);

        public Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct = default) =>
            Task.FromResult(Has(user, permission));

        public bool Has(ClaimsPrincipal user, string permission)
        {
            if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(permission)) return false;
            if (user.IsInRole(RoleNames.SuperAdmin)) return true;
            return permission.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(_keys.Contains);
        }

        public Task PreloadAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.CompletedTask;
        public void InvalidateAll() { }
    }

    private static ClaimsPrincipal Signed(params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "u1") };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    private static async Task<bool> RunHandlerAsync(IPermissionService svc, ClaimsPrincipal user, string permission)
    {
        var requirement = new PermissionRequirement(permission);
        var ctx = new AuthorizationHandlerContext(new[] { requirement }, user, null);
        await new PermissionHandler(svc).HandleAsync(ctx);
        return ctx.HasSucceeded;
    }

    [Fact]
    public async Task Handler_super_admin_bypasses_every_permission()
    {
        var svc = new FakePermissions(); // holds nothing
        Assert.True(await RunHandlerAsync(svc, Signed(RoleNames.SuperAdmin), Permissions.Users.View));
        Assert.True(await RunHandlerAsync(svc, Signed(RoleNames.SuperAdmin), "anything.at.all"));
    }

    [Fact]
    public async Task Handler_allows_a_granted_permission_and_denies_others()
    {
        var svc = new FakePermissions(Permissions.Users.View);
        Assert.True(await RunHandlerAsync(svc, Signed("Custom"), Permissions.Users.View));
        Assert.False(await RunHandlerAsync(svc, Signed("Custom"), Permissions.Users.Delete));
    }

    [Fact]
    public async Task Handler_any_of_list_needs_just_one_key()
    {
        var svc = new FakePermissions(Permissions.Users.Edit);
        Assert.True(await RunHandlerAsync(svc, Signed(), Permissions.Users.View + "|" + Permissions.Users.Edit));
        Assert.False(await RunHandlerAsync(svc, Signed(), Permissions.Users.View + "|" + Permissions.Users.Delete));
    }

    [Fact]
    public async Task Handler_denies_anonymous_even_when_the_key_exists()
    {
        var svc = new FakePermissions(Permissions.Users.View);
        Assert.False(await RunHandlerAsync(svc, Anonymous(), Permissions.Users.View));
    }

    [Fact]
    public async Task Handler_does_not_fail_the_requirement_explicitly()
    {
        var svc = new FakePermissions();
        var requirement = new PermissionRequirement(Permissions.Users.View);
        var ctx = new AuthorizationHandlerContext(new[] { requirement }, Signed(), null);
        await new PermissionHandler(svc).HandleAsync(ctx);
        Assert.False(ctx.HasSucceeded);
        Assert.False(ctx.HasFailed);
    }

    [Fact]
    public async Task Policy_provider_builds_permission_policies_on_demand()
    {
        var provider = new PermissionPolicyProvider(Options.Create(new AuthorizationOptions()));
        var policy = await provider.GetPolicyAsync("perm:" + Permissions.Users.View + "|" + Permissions.Users.Edit);

        Assert.NotNull(policy);
        var req = Assert.Single(policy!.Requirements.OfType<PermissionRequirement>());
        Assert.Equal(Permissions.Users.View + "|" + Permissions.Users.Edit, req.Permission);
        Assert.Contains(policy.Requirements, r => r is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);
    }

    [Fact]
    public async Task Policy_provider_still_serves_regular_and_default_policies()
    {
        var options = new AuthorizationOptions();
        options.AddPolicy("custom", p => p.RequireAuthenticatedUser());
        var provider = new PermissionPolicyProvider(Options.Create(options));

        Assert.NotNull(await provider.GetPolicyAsync("custom"));
        Assert.Null(await provider.GetPolicyAsync("does-not-exist"));
        Assert.NotNull(await provider.GetDefaultPolicyAsync());
    }

    [Fact]
    public async Task Policy_end_to_end_super_admin_passes_and_plain_user_fails()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IPermissionService>(new FakePermissions(Permissions.Users.View));
        services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        services.AddAuthorization();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        using var sp = services.BuildServiceProvider();
        var auth = sp.GetRequiredService<IAuthorizationService>();

        Assert.True((await auth.AuthorizeAsync(Signed(RoleNames.SuperAdmin), null, "perm:nothing.granted")).Succeeded);
        Assert.True((await auth.AuthorizeAsync(Signed(), null, "perm:" + Permissions.Users.View)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(Signed(), null, "perm:" + Permissions.Users.Delete)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(Anonymous(), null, "perm:" + Permissions.Users.View)).Succeeded);
    }

    [Fact]
    public void HasPermission_attribute_maps_keys_to_a_policy_name()
    {
        var one = new HasPermissionAttribute(Permissions.Users.View);
        Assert.Equal("perm:" + Permissions.Users.View, one.Policy);
        Assert.Equal(new[] { Permissions.Users.View }, one.Permissions);

        var many = new HasPermissionAttribute(Permissions.Users.View, Permissions.Users.Edit);
        Assert.Equal("perm:" + Permissions.Users.View + "|" + Permissions.Users.Edit, many.Policy);
    }

    [Fact]
    public void HasPermission_attribute_requires_at_least_one_key()
    {
        Assert.Throws<ArgumentException>(() => new HasPermissionAttribute());
        Assert.Throws<ArgumentException>(() => new HasPermissionAttribute(Array.Empty<string>()));
    }

    // ------------------------------------------------------------------------ tag helper

    private sealed class FakeView : IViewPermission
    {
        private readonly HashSet<string> _allowed;
        public FakeView(params string[] allowed) => _allowed = new HashSet<string>(allowed);
        public bool Can(string permission) => _allowed.Contains(permission);
    }

    private static (TagHelperContext, TagHelperOutput) TagParts(string? permissionValue)
    {
        var attrs = new TagHelperAttributeList { { "asp-permission", permissionValue ?? "" }, { "href", "/x" } };
        var context = new TagHelperContext("a", attrs, new Dictionary<object, object>(), Guid.NewGuid().ToString("N"));
        var output = new TagHelperOutput("a", new TagHelperAttributeList(attrs),
            (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        output.Content.SetContent("inner");
        return (context, output);
    }

    [Fact]
    public void TagHelper_keeps_the_element_and_strips_its_own_attribute_when_allowed()
    {
        var (ctx, output) = TagParts(Permissions.Users.View);
        new PermissionTagHelper(new FakeView(Permissions.Users.View)) { Permission = Permissions.Users.View }.Process(ctx, output);

        Assert.Equal("a", output.TagName);
        Assert.False(output.Attributes.ContainsName("asp-permission"));
        Assert.True(output.Attributes.ContainsName("href"));
        Assert.Equal("inner", output.Content.GetContent());
    }

    [Fact]
    public void TagHelper_suppresses_output_when_not_allowed()
    {
        var (ctx, output) = TagParts(Permissions.Users.Delete);
        new PermissionTagHelper(new FakeView(Permissions.Users.View)) { Permission = Permissions.Users.Delete }.Process(ctx, output);

        Assert.Null(output.TagName);
        Assert.True(output.Content.IsEmptyOrWhiteSpace);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TagHelper_hides_the_element_for_a_blank_permission(string? value)
    {
        var (ctx, output) = TagParts(value);
        new PermissionTagHelper(new FakeView("")) { Permission = value }.Process(ctx, output);
        Assert.Null(output.TagName);
    }

    [Fact]
    public void TagHelper_runs_before_other_helpers()
    {
        Assert.True(new PermissionTagHelper(new FakeView()).Order < 0);
    }

    [Fact]
    public void ViewPermission_is_false_without_an_http_context_or_signed_in_user()
    {
        var accessor = new HttpContextAccessor { HttpContext = null };
        var perms = new FakePermissions(Permissions.Users.View);
        Assert.False(new ViewPermission(accessor, perms).Can(Permissions.Users.View));

        accessor.HttpContext = new DefaultHttpContext { User = Anonymous() };
        Assert.False(new ViewPermission(accessor, perms).Can(Permissions.Users.View));

        accessor.HttpContext = new DefaultHttpContext { User = Signed() };
        Assert.True(new ViewPermission(accessor, perms).Can(Permissions.Users.View));
    }
}

/// <summary>T1: the real PermissionService against the seeded role/claim tables.</summary>
public class T1PermissionServiceTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public T1PermissionServiceTests(BakkahWebFactory factory)
    {
        _factory = factory;
        _factory.SeedAsync().GetAwaiter().GetResult();
    }

    private static ClaimsPrincipal Principal(string userId, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static async Task<string> NewUserWithRoleAsync(IServiceProvider sp, string roleName, params string[] keys)
    {
        var created = await sp.GetRequiredService<IRolePermissionService>().CreateRoleAsync(roleName, keys);
        Assert.True(created.Success, created.Error);
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var email = roleName.ToLowerInvariant() + "@example.test";
        var user = new ApplicationUser
        {
            UserName = email, Email = email, FirstName = "T", LastName = "One", EmailConfirmed = true, IsActive = true
        };
        Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
        Assert.True((await um.AddToRoleAsync(user, roleName)).Succeeded);
        return user.Id;
    }

    [Fact]
    public async Task Role_claims_allow_granted_keys_and_deny_the_rest()
    {
        using var scope = _factory.Services.CreateScope();
        var id = await NewUserWithRoleAsync(scope.ServiceProvider, "T1Viewer", Permissions.Users.View);
        var svc = scope.ServiceProvider.GetRequiredService<IPermissionService>();

        Assert.True(await svc.HasPermissionAsync(Principal(id), Permissions.Users.View));
        Assert.False(await svc.HasPermissionAsync(Principal(id), Permissions.Users.Delete));
        Assert.True(await svc.HasPermissionAsync(Principal(id), Permissions.Users.Delete + "|" + Permissions.Users.View));
        Assert.False(await svc.HasPermissionAsync(Principal(id), ""));
    }

    [Fact]
    public async Task Super_admin_role_holds_every_catalog_key_and_bypasses_the_database()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPermissionService>();

        // principal with the role claim but no database user at all
        Assert.True(await svc.HasPermissionAsync(Principal("ghost", RoleNames.SuperAdmin), Permissions.Users.Delete));

        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await um.FindByEmailAsync("admin@bakkahholdings.com");
        Assert.NotNull(admin);
        var set = await svc.GetUserPermissionsAsync(admin!.Id);
        Assert.Equal(Permissions.AllKeys.Count, set.Count);
    }

    [Fact]
    public async Task Unknown_user_anonymous_and_missing_id_have_no_permissions()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPermissionService>();

        Assert.False(await svc.HasPermissionAsync(Principal("no-such-user"), Permissions.Users.View));
        Assert.False(await svc.HasPermissionAsync(new ClaimsPrincipal(new ClaimsIdentity()), Permissions.Users.View));
        var noId = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "x") }, "test"));
        Assert.False(await svc.HasPermissionAsync(noId, Permissions.Users.View));
        Assert.Empty(await svc.GetUserPermissionsAsync(""));
    }

    [Fact]
    public async Task Changing_role_permissions_takes_effect_immediately_despite_the_cache()
    {
        using var scope = _factory.Services.CreateScope();
        var id = await NewUserWithRoleAsync(scope.ServiceProvider, "T1Dynamic", Permissions.Users.View);
        var svc = scope.ServiceProvider.GetRequiredService<IPermissionService>();
        var roles = scope.ServiceProvider.GetRequiredService<IRolePermissionService>();

        Assert.True(await svc.HasPermissionAsync(Principal(id), Permissions.Users.View)); // primes the cache
        Assert.False(await svc.HasPermissionAsync(Principal(id), Permissions.Users.Edit));

        await roles.SetRolePermissionsAsync("T1Dynamic", new[] { Permissions.Users.Edit });

        Assert.False(await svc.HasPermissionAsync(Principal(id), Permissions.Users.View));
        Assert.True(await svc.HasPermissionAsync(Principal(id), Permissions.Users.Edit));
    }

    [Fact]
    public async Task Sync_check_for_views_needs_a_preload_and_never_blocks()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var id = await NewUserWithRoleAsync(sp, "T1Preload", Permissions.Users.View);
        var svc = sp.GetRequiredService<IPermissionService>();
        var user = Principal(id);

        sp.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { RequestServices = sp };

        Assert.False(svc.Has(user, Permissions.Users.View)); // nothing preloaded yet
        await svc.PreloadAsync(user);
        Assert.True(svc.Has(user, Permissions.Users.View));
        Assert.False(svc.Has(user, Permissions.Users.Delete));
        Assert.True(svc.Has(Principal("x", RoleNames.SuperAdmin), Permissions.Users.Delete));
    }
}
