using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>T4: anonymous visitors, users without permission and runtime-created roles against every dashboard route.</summary>
public class T4AccessControlTests : IClassFixture<BakkahWebFactory>
{
    private static readonly string[] Areas = { "Admin", "Agent", "User" };

    private readonly WebApplicationFactory<Program> _app;

    public T4AccessControlTests(BakkahWebFactory factory)
    {
        _app = T4.Open(factory, headerAuth: true);
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    private static bool IsRefusal(HttpResponseMessage r) =>
        r.StatusCode == HttpStatusCode.Forbidden
        || (r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
            && (r.Headers.Location?.OriginalString.Contains("access-denied", StringComparison.OrdinalIgnoreCase) ?? false));

    private static bool IsLoginRedirect(HttpResponseMessage r) =>
        r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
        && (r.Headers.Location?.OriginalString.Contains("Login", StringComparison.OrdinalIgnoreCase) ?? false);

    private async Task<string> NewUserWithRoleAsync(string roleName, params string[] permissionKeys)
    {
        using var scope = _app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var created = await sp.GetRequiredService<IRolePermissionService>().CreateRoleAsync(roleName, permissionKeys);
        Assert.True(created.Success, created.Error);

        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"t4-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "T4", LastName = "Tester", EmailConfirmed = true, IsActive = true };
        var result = await um.CreateAsync(user, "Test-Pass-123!");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Description)));
        Assert.True((await um.AddToRoleAsync(user, roleName)).Succeeded);

        sp.GetRequiredService<IPermissionService>().InvalidateAll();
        return user.Id;
    }

    [Fact]
    public void Route_discovery_finds_the_dashboard_routes()
    {
        foreach (var area in Areas)
            Assert.NotEmpty(T4.AreaRoutes(_app.Services, area));
        Assert.True(T4.AreaRoutes(_app.Services, "Admin").Count > 20);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Agent")]
    [InlineData("User")]
    public async Task Anonymous_visitors_are_redirected_to_login_on_every_route_of_the_area(string area)
    {
        var client = T4.Client(_app);
        var failures = new List<string>();
        foreach (var route in T4.AreaRoutes(_app.Services, area).Where(r => !r.AllowsAnonymous))
        {
            var response = await client.GetAsync(route.Url);
            // With the header scheme as default, an unauthenticated challenge may also answer 401.
            if (!(IsLoginRedirect(response) || response.StatusCode == HttpStatusCode.Unauthorized))
                failures.Add($"{route.Url} -> {(int)response.StatusCode}");
        }
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Agent")]
    [InlineData("User")]
    public async Task A_signed_in_user_without_permissions_is_refused_on_every_permission_protected_route(string area)
    {
        var client = T4.Client(_app, userId: "t4-stranger-without-roles");
        var failures = new List<string>();
        var routes = T4.AreaRoutes(_app.Services, area).Where(r => r.RequiresPermission && !r.AllowsAnonymous).ToList();
        Assert.NotEmpty(routes);
        foreach (var route in routes)
        {
            var response = await client.GetAsync(route.Url);
            if (!IsRefusal(response)) failures.Add($"{route.Url} -> {(int)response.StatusCode}");
        }
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Fact]
    public void Every_admin_route_is_protected_by_a_permission_or_explicitly_anonymous()
    {
        var unprotected = T4.AreaRoutes(_app.Services, "Admin")
            .Where(r => !r.RequiresPermission && !r.AllowsAnonymous).Select(r => r.Url).ToList();
        Assert.True(unprotected.Count == 0, "Admin routes without [HasPermission]: " + string.Join(", ", unprotected));
    }

    [Fact]
    public async Task A_role_created_at_runtime_with_one_permission_reaches_exactly_that_page()
    {
        var userId = await NewUserWithRoleAsync("T4 Faq Reader " + Guid.NewGuid().ToString("N")[..6], Permissions.Faqs.View);
        var client = T4.Client(_app, userId: userId);

        var allowed = await client.GetAsync("/Admin/FAQs");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        foreach (var url in new[] { "/Admin/Dashboard", "/Admin/Blogs", "/Admin/Properties", "/Admin/Roles", "/Admin/Users",
                     "/Admin/FAQs/Create", "/Admin/PaymentSettings", "/Admin/Payments" })
        {
            var response = await client.GetAsync(url);
            Assert.True(IsRefusal(response), $"{url} -> {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task The_sidebar_of_that_role_shows_exactly_the_one_permitted_item()
    {
        var userId = await NewUserWithRoleAsync("T4 Sidebar One " + Guid.NewGuid().ToString("N")[..6], Permissions.Faqs.View);
        var html = await (await T4.Client(_app, userId: userId).GetAsync("/Admin/FAQs")).Content.ReadAsStringAsync();

        var sidebar = T4.Between(html, "<aside class=\"dash-sidebar\"", "</aside>");
        Assert.False(string.IsNullOrEmpty(sidebar), "sidebar not rendered");
        var adminLinks = Regex.Matches(sidebar, "href=\"(/Admin/[^\"]*)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(new[] { "/Admin/FAQs" }, adminLinks);
    }

    [Fact]
    public async Task The_sidebar_of_a_two_permission_role_shows_exactly_those_two_items()
    {
        var userId = await NewUserWithRoleAsync("T4 Sidebar Two " + Guid.NewGuid().ToString("N")[..6], Permissions.Faqs.View, Permissions.Testimonials.View);
        var html = await (await T4.Client(_app, userId: userId).GetAsync("/Admin/FAQs")).Content.ReadAsStringAsync();

        var sidebar = T4.Between(html, "<aside class=\"dash-sidebar\"", "</aside>");
        var adminLinks = Regex.Matches(sidebar, "href=\"(/Admin/[^\"]*)\"").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();
        Assert.Equal(new[] { "/Admin/FAQs", "/Admin/Testimonials" }, adminLinks);
    }

    [Fact]
    public async Task Removing_a_permission_from_the_role_takes_effect_for_the_next_request()
    {
        var roleName = "T4 Revocable " + Guid.NewGuid().ToString("N")[..6];
        var userId = await NewUserWithRoleAsync(roleName, Permissions.Faqs.View);
        var client = T4.Client(_app, userId: userId);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Admin/FAQs")).StatusCode);

        using (var scope = _app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRolePermissionService>()
                .SetRolePermissionsAsync(roleName, new[] { Permissions.Testimonials.View });
            scope.ServiceProvider.GetRequiredService<IPermissionService>().InvalidateAll();
        }

        Assert.True(IsRefusal(await client.GetAsync("/Admin/FAQs")));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Admin/Testimonials")).StatusCode);
    }

    [Fact]
    public async Task Post_actions_refuse_a_user_without_permission_before_anything_else()
    {
        var client = T4.Client(_app, userId: "t4-stranger-without-roles");
        foreach (var url in new[] { "/Admin/Roles/Delete/Agent", "/Admin/FAQs/Delete/1", "/Admin/Properties/Delete/1" })
        {
            var response = await client.PostAsync(url, new FormUrlEncodedContent(new Dictionary<string, string>()));
            Assert.True(IsRefusal(response), $"{url} -> {(int)response.StatusCode}");
        }
    }
}
