using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

public class TeamModuleTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public TeamModuleTests(BakkahWebFactory factory)
    {
        _factory = factory;
        factory.SeedAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public void Team_i18n_files_have_identical_keys()
    {
        static HashSet<string> Keys(string lang)
        {
            var json = File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "team.json"));
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)!.Keys.ToHashSet();
        }
        var en = Keys("en");
        var bn = Keys("bn");
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(bn));
        Assert.Empty(bn.Except(en));
        Assert.All(en, k => Assert.StartsWith("team.", k));
    }

    [Fact]
    public async Task Service_creates_orders_hides_and_protects_groups()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ITeamService>();

        var group = await svc.SaveGroupAsync(new TeamGroup { NameEn = "Advisors Test", NameBn = "উপদেষ্টা", SortOrder = 50 });
        Assert.False(string.IsNullOrWhiteSpace(group.Slug));

        var a = await svc.SaveMemberAsync(new TeamMember { NameEn = "Alpha Tester", TeamGroupId = group.Id, SortOrder = 10, LinkedIn = "javascript:alert(1)" });
        var b = await svc.SaveMemberAsync(new TeamMember { NameEn = "Beta Tester", TeamGroupId = group.Id, SortOrder = 20 });
        Assert.Null(a.LinkedIn); // unsafe URL dropped
        Assert.NotEqual(a.Slug, b.Slug);

        // unique slug even for the same name
        var dup = await svc.SaveMemberAsync(new TeamMember { NameEn = "Alpha Tester", TeamGroupId = group.Id, SortOrder = 30 });
        Assert.NotEqual(a.Slug, dup.Slug);

        await svc.ReorderMembersAsync(group.Id, new[] { b.Id, a.Id });
        var ordered = await svc.GetMembersAsync(group.Id);
        Assert.Equal(b.Id, ordered[0].Id);

        // hidden members are not public
        var hidden = await svc.GetMemberAsync(b.Id);
        hidden!.IsActive = false;
        await svc.SaveMemberAsync(hidden);
        Assert.Null(await svc.GetPublicMemberBySlugAsync(b.Slug));
        Assert.NotNull(await svc.GetPublicMemberBySlugAsync(a.Slug));

        // a group with members cannot be deleted
        Assert.False(await svc.DeleteGroupAsync(group.Id, "test"));
        foreach (var m in await svc.GetMembersAsync(group.Id)) await svc.DeleteMemberAsync(m.Id, "test");
        Assert.True(await svc.DeleteGroupAsync(group.Id, "test"));
    }

    [Fact]
    public async Task Public_team_page_renders_and_unknown_profile_is_404()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<ITeamService>();
            var g = await svc.SaveGroupAsync(new TeamGroup { NameEn = "Board Page Test", SortOrder = 1 });
            await svc.SaveMemberAsync(new TeamMember
            {
                NameEn = "Public Person", RoleEn = "Chair", TeamGroupId = g.Id, Slug = "public-person",
                BioBulletsEn = "First point\nSecond point"
            });
        }

        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var index = await client.GetAsync("/team");
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        var html = await index.Content.ReadAsStringAsync();
        Assert.Contains("Public Person", html);
        Assert.Contains("/team/public-person", html);

        var profile = await client.GetAsync("/team/public-person");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        Assert.Contains("First point", await profile.Content.ReadAsStringAsync());

        var missing = await client.GetAsync("/team/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [InlineData("/Admin/TeamMembers")]
    [InlineData("/Admin/TeamGroups")]
    public async Task Admin_team_pages_require_sign_in(string url)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var res = await client.GetAsync(url);
        Assert.True(res.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            "Expected an auth challenge but got " + res.StatusCode);
    }
}
