using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Tests;

public class HttpSmokeTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public HttpSmokeTests(BakkahWebFactory factory)
    {
        _factory = factory;
        _factory.SeedAsync().GetAwaiter().GetResult();
    }

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Health_live_is_ok()
    {
        var response = await Client().GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Language_switch_sets_the_culture_cookie_and_redirects_locally()
    {
        var response = await Client().GetAsync("/Localization/Set?culture=bn&returnUrl=%2FProperty");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Property", response.Headers.Location!.OriginalString);
        var cookies = string.Join(";", response.Headers.GetValues("Set-Cookie"));
        Assert.Contains(".AspNetCore.Culture", cookies);
        Assert.Contains("uic%3Dbn", cookies);
    }

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("//evil.example")]
    [InlineData("javascript:alert(1)")]
    public async Task Language_switch_never_redirects_off_site(string returnUrl)
    {
        var response = await Client().GetAsync("/Localization/Set?culture=en&returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Unsupported_culture_falls_back_to_english()
    {
        var response = await Client().GetAsync("/Localization/Set?culture=xx");
        var cookies = string.Join(";", response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("uic%3Den", cookies);
    }

    [Fact]
    public async Task Anonymous_visitors_on_the_access_denied_page_are_sent_to_login()
    {
        var response = await Client().GetAsync("/access-denied");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Login", response.Headers.Location!.OriginalString, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Admin_area_redirects_anonymous_users_to_login_not_404()
    {
        var response = await Client().GetAsync("/Admin/Dashboard");
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found, response.StatusCode.ToString());
        Assert.Contains("Login", response.Headers.Location!.OriginalString, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Reflection checks over the compiled web assembly.</summary>
public class ControllerPolicyTests
{
    private static readonly Assembly Web = typeof(Program).Assembly;

    private static IEnumerable<Type> Controllers() =>
        Web.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));

    [Fact]
    public void Foundation_controllers_are_explicitly_anonymous()
    {
        foreach (var name in new[] { "LocalizationController", "AccessController" })
        {
            var type = Controllers().Single(t => t.Name == name);
            foreach (var action in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                Assert.NotEmpty(action.GetCustomAttributes<AllowAnonymousAttribute>());
        }
    }

    [Fact]
    public void Every_HasPermission_key_in_the_codebase_exists_in_the_catalog()
    {
        var keys = new List<string>();
        foreach (var type in Controllers())
        {
            keys.AddRange(type.GetCustomAttributes<HasPermissionAttribute>(true).SelectMany(a => a.Permissions));
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                keys.AddRange(m.GetCustomAttributes<HasPermissionAttribute>(true).SelectMany(a => a.Permissions));
        }
        Assert.All(keys, k => Assert.True(Permissions.IsKnown(k), "Unknown permission key: " + k));
    }

    [Fact]
    public void Every_action_is_protected_or_explicitly_anonymous()
    {
        var unprotected = new List<string>();
        foreach (var type in Controllers())
        {
            var classProtected = type.GetCustomAttributes(true).Any(a => a is AuthorizeAttribute or AllowAnonymousAttribute);
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                         .Where(m => m.GetCustomAttributes<NonActionAttribute>().Count() == 0))
            {
                var methodProtected = m.GetCustomAttributes(true).Any(a => a is AuthorizeAttribute or AllowAnonymousAttribute);
                if (!classProtected && !methodProtected) unprotected.Add($"{type.Name}.{m.Name}");
            }
        }
        Assert.Empty(unprotected);
    }

    [Fact]
    public void No_controller_uses_role_based_authorization()
    {
        var offenders = Controllers().SelectMany(t => t.GetCustomAttributes<AuthorizeAttribute>(true)
            .Where(a => !string.IsNullOrEmpty(a.Roles)).Select(_ => t.Name)).Distinct().ToList();
        Assert.Empty(offenders);
    }
}

/// <summary>Repository-wide rules from the project brief.</summary>
public class RepositoryPolicyTests
{
    private static readonly string[] Extensions = { ".cs", ".cshtml", ".css", ".js", ".json", ".md", ".razor", ".html", ".xml", ".txt", ".yml" };
    private static readonly string[] SkipDirs = { "bin", "obj", "lib", "logs", "node_modules", "_backup", "Migrations", "DataProtection-Keys", ".vs" };

    // Built at runtime so this file itself never contains the strings it forbids.
    private static readonly Regex[] Forbidden =
    {
        new("North" + @"\s?" + "Avenue", RegexOptions.IgnoreCase),
        new("north" + "avenue", RegexOptions.IgnoreCase),
        new(@"\b" + "N" + "AP" + @"\b"),
    };

    private static IEnumerable<string> Files(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var parts = file.Substring(root.Length).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Any(p => SkipDirs.Contains(p, StringComparer.OrdinalIgnoreCase))) continue;
            if (!Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
            if (new FileInfo(file).Length > 2_000_000) continue;
            yield return file;
        }
    }

    [Fact]
    public void No_former_owner_branding_in_source_tests_or_docs()
    {
        var offenders = new List<string>();
        var roots = new[] { TestPaths.Src(), Path.Combine(TestPaths.RepoRoot, "tests") }
            .Concat(Directory.Exists(Path.Combine(TestPaths.RepoRoot, "..", "docs")) ? new[] { Path.GetFullPath(Path.Combine(TestPaths.RepoRoot, "..", "docs")) } : Array.Empty<string>());
        foreach (var root in roots)
            foreach (var file in Files(root))
            {
                var text = File.ReadAllText(file);
                if (Forbidden.Any(r => r.IsMatch(text))) offenders.Add(file);
            }
        Assert.Empty(offenders);
    }

    [Fact]
    public void Committed_appsettings_contain_no_secret_values()
    {
        var path = TestPaths.WebProject("appsettings.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var secrets = new List<string>();
        void Walk(JsonElement e, string prefix)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject()) Walk(p.Value, prefix + "/" + p.Name);
                    break;
                case JsonValueKind.String:
                    if (Regex.IsMatch(prefix, "password|secret|privatekey|private_key|apikey", RegexOptions.IgnoreCase)
                        && !string.IsNullOrWhiteSpace(e.GetString()))
                        secrets.Add(prefix);
                    break;
            }
        }
        Walk(doc.RootElement, "");
        Assert.Empty(secrets);
    }

    [Fact]
    public void Design_system_files_exist_and_use_the_bakkah_palette()
    {
        var css = File.ReadAllText(TestPaths.WebProject("wwwroot", "css", "bakkah.css"));
        Assert.Contains("--primary: #E11D2E", css);
        Assert.Contains("--primary-dark: #B3121F", css);
        Assert.Contains("[data-theme=\"dark\"]", css);
        Assert.Contains(".btn-primary", css);
        Assert.Contains(".site-header", css);
        Assert.Contains(".dash-shell", css);
        Assert.Contains(".team-grid", css);
        Assert.True(File.Exists(TestPaths.WebProject("wwwroot", "js", "bakkah.js")));
        // the retired palette must not leak into the new design system
        Assert.DoesNotContain("061058", css, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("d4af37", css, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Foundation_design_system_does_not_contain_inline_event_handlers()
    {
        var js = File.ReadAllText(TestPaths.WebProject("wwwroot", "js", "bakkah.js"));
        Assert.DoesNotContain("eval(", js);
        Assert.DoesNotContain("innerHTML", js);
    }
}
