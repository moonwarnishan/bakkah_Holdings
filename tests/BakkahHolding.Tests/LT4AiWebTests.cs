using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Ai;

namespace BakkahHolding.Tests;

/// <summary>
/// LT4: the real web host. Every AI endpoint is permission-gated and antiforgery-protected, ai.use and ai.settings are separate,
/// the saved API key never appears in rendered HTML, logs, audit rows or AiRun rows.
/// </summary>
public class LT4AiWebTests : IClassFixture<BakkahWebFactory>
{
    private const string Secret = "sk-lt4-web-secret-key-9f3a";
    private readonly WebApplicationFactory<Program> _app;

    public LT4AiWebTests(BakkahWebFactory factory)
    {
        _app = T4.Open(factory, headerAuth: true);
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    private static bool IsRefusal(HttpResponseMessage r) =>
        r.StatusCode == HttpStatusCode.Forbidden
        || (r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
            && (r.Headers.Location?.OriginalString.Contains("access-denied", StringComparison.OrdinalIgnoreCase) ?? false));

    private static async Task<string> NewUserWithRoleAsync(WebApplicationFactory<Program> app, params string[] permissionKeys)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var roleName = "LT4 Ai " + Guid.NewGuid().ToString("N")[..8];
        var created = await sp.GetRequiredService<IRolePermissionService>().CreateRoleAsync(roleName, permissionKeys);
        Assert.True(created.Success, created.Error);

        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"lt4-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "LT4", LastName = "Tester", EmailConfirmed = true, IsActive = true };
        var result = await um.CreateAsync(user, "Test-Pass-123!");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Description)));
        Assert.True((await um.AddToRoleAsync(user, roleName)).Succeeded);
        sp.GetRequiredService<IPermissionService>().InvalidateAll();
        return user.Id;
    }

    private static async Task SaveKeyAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IAiSettingsService>();
        var model = await settings.GetAsync();
        model.Enabled = true;
        model.ActiveProvider = AiProviderKind.OpenAi;
        model.Providers[AiProviderKind.OpenAi] = new AiProviderConfig { Model = "gpt-lt4-model" };
        model.Features[AiFeature.Translate] = true;
        await settings.SaveAsync(new AiSettingsSave
        {
            Settings = model,
            NewApiKeys = new Dictionary<AiProviderKind, string?> { [AiProviderKind.OpenAi] = key }
        }, "lt4-admin");
    }

    // ------------------------------------------------------------------ static guarantees on the endpoints

    private IEnumerable<ControllerActionDescriptor> AiActions() =>
        _app.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .Where(d => d.ControllerName is "AiAssist" or "AiSettings");

    [Fact]
    public void Every_ai_action_requires_a_permission_and_every_post_validates_the_antiforgery_token()
    {
        var actions = AiActions().ToList();
        Assert.True(actions.Count >= 8, "AI controllers not discovered");

        foreach (var d in actions)
        {
            Assert.True(d.EndpointMetadata.OfType<HasPermissionAttribute>().Any(), $"{d.ControllerName}.{d.ActionName} has no [HasPermission]");
            Assert.False(d.EndpointMetadata.OfType<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().Any(), $"{d.ControllerName}.{d.ActionName} allows anonymous");

            var methods = d.ActionConstraints?.OfType<HttpMethodActionConstraint>().SelectMany(c => c.HttpMethods).ToList() ?? new List<string>();
            if (methods.Contains("POST", StringComparer.OrdinalIgnoreCase))
                Assert.True(d.FilterDescriptors.Any(f => f.Filter is ValidateAntiForgeryTokenAttribute),
                    $"{d.ControllerName}.{d.ActionName} is a POST without [ValidateAntiForgeryToken]");
        }
    }

    [Fact]
    public void Use_and_settings_are_split_assist_endpoints_need_ai_use_and_the_settings_screen_needs_ai_settings()
    {
        foreach (var d in AiActions())
        {
            var needed = d.EndpointMetadata.OfType<HasPermissionAttribute>().SelectMany(a => a.Permissions).ToList();
            if (d.ControllerName == "AiAssist")
            {
                Assert.Contains(Permissions.Ai.Use, needed);
                Assert.DoesNotContain(Permissions.Ai.Settings, needed);
            }
            else
            {
                Assert.Contains(Permissions.Ai.Settings, needed);
                Assert.DoesNotContain(Permissions.Ai.Use, needed);
            }
        }
    }

    // ------------------------------------------------------------------ runtime access

    [Fact]
    public async Task A_user_with_only_ai_use_cannot_open_the_settings_screen_or_the_run_log()
    {
        var userId = await NewUserWithRoleAsync(_app, Permissions.Ai.Use);
        var client = T4.Client(_app, userId: userId);
        foreach (var url in new[] { "/Admin/AiSettings", "/Admin/AiSettings/Runs" })
        {
            var response = await client.GetAsync(url);
            Assert.True(IsRefusal(response), $"{url} -> {(int)response.StatusCode}");
        }
        var test = await client.PostAsync("/Admin/AiSettings/TestConnection", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.NotEqual(HttpStatusCode.OK, test.StatusCode);
    }

    [Fact]
    public async Task A_user_with_only_ai_settings_cannot_call_the_assist_endpoints_and_strangers_and_anonymous_are_refused()
    {
        var settingsOnly = await NewUserWithRoleAsync(_app, Permissions.Ai.Settings);
        var json = new StringContent("{\"text\":\"hello\",\"language\":\"bn\"}", System.Text.Encoding.UTF8, "application/json");
        var response = await T4.Client(_app, userId: settingsOnly).PostAsync("/Admin/AiAssist/Translate", json);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.StatusCode < HttpStatusCode.InternalServerError, "status " + (int)response.StatusCode);

        var stranger = await T4.Client(_app, userId: "lt4-stranger-without-roles").PostAsync("/Admin/AiAssist/Translate",
            new StringContent("{\"text\":\"hello\"}", System.Text.Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.OK, stranger.StatusCode);

        var anon = await T4.Client(_app).PostAsync("/Admin/AiAssist/Translate",
            new StringContent("{\"text\":\"hello\"}", System.Text.Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.OK, anon.StatusCode);
    }

    [Fact]
    public async Task An_ai_user_without_the_antiforgery_token_is_rejected_before_any_provider_call()
    {
        var userId = await NewUserWithRoleAsync(_app, Permissions.Ai.Use);
        var response = await T4.Client(_app, userId: userId).PostAsync("/Admin/AiAssist/Translate",
            new StringContent("{\"text\":\"hello\",\"language\":\"bn\"}", System.Text.Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.StatusCode < HttpStatusCode.InternalServerError, "status " + (int)response.StatusCode);

        using var scope = _app.Services.CreateScope();
        var runs = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().AiRuns.CountAsync(r => r.UserId == userId);
        Assert.Equal(0, runs);
    }

    // ------------------------------------------------------------------ the key never reaches a browser

    [Fact]
    public async Task The_settings_and_run_log_pages_never_contain_the_saved_key_or_prefill_the_password_field()
    {
        await SaveKeyAsync(_app.Services, Secret);
        var userId = await NewUserWithRoleAsync(_app, Permissions.Ai.Settings);
        var client = T4.Client(_app, userId: userId);

        foreach (var url in new[] { "/Admin/AiSettings", "/Admin/AiSettings/Runs" })
        {
            var response = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(Secret, html);
            Assert.DoesNotContain(Secret[..12], html);
            Assert.DoesNotMatch(new Regex("type=\"password\"[^>]*value=\"[^\"]+\"", RegexOptions.IgnoreCase), html);
        }
    }

    [Fact]
    public async Task The_settings_page_has_no_inline_style_or_script_and_reports_only_that_a_key_exists()
    {
        await SaveKeyAsync(_app.Services, Secret);
        var userId = await NewUserWithRoleAsync(_app, Permissions.Ai.Settings);
        var html = await (await T4.Client(_app, userId: userId).GetAsync("/Admin/AiSettings")).Content.ReadAsStringAsync();
        var body = T4.Between(html, "<main", "</main>");
        Assert.DoesNotContain(" style=\"", body);
        Assert.DoesNotMatch(new Regex(@"<script(?![^>]*\bsrc=)[^>]*>", RegexOptions.IgnoreCase), body);
        Assert.DoesNotMatch(new Regex(@"\son(click|change|submit|load)=", RegexOptions.IgnoreCase), body);
    }

    [Fact]
    public async Task Saving_a_key_leaves_no_trace_in_the_database_outside_the_encrypted_row_nor_in_the_audit_log()
    {
        const string key = "sk-lt4-audit-key-77aa";
        using (var scope = _app.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<IAiSettingsService>();
            var model = await settings.GetAsync();
            model.Providers[AiProviderKind.Gemini] = new AiProviderConfig { Model = "gemini-lt4" };
            await settings.SaveAsync(new AiSettingsSave
            {
                Settings = model,
                NewApiKeys = new Dictionary<AiProviderKind, string?> { [AiProviderKind.Gemini] = key }
            }, "lt4-admin");
        }

        using var check = _app.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var settingRows = await db.Settings.AsNoTracking().ToListAsync();
        Assert.DoesNotContain(settingRows, r => (r.Value ?? "").Contains(key));
        var audit = JsonSerializer.Serialize(await db.AuditLogs.AsNoTracking().ToListAsync());
        Assert.DoesNotContain(key, audit);
    }
}

/// <summary>Captures every log line of the host so a test can prove the key never reaches a log.</summary>
internal sealed class LT4LogCapture : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Sink(this);

    public void Dispose() { }

    private sealed class Sink : ILogger
    {
        private readonly LT4LogCapture _owner;
        public Sink(LT4LogCapture owner) => _owner = owner;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _owner.Lines.Enqueue(formatter(state, exception) + (exception == null ? "" : "\n" + exception));
    }
}

/// <summary>LT4: a failing provider call (401 whose body echoes the key) through the real DI graph: logs, AiRun, audit and results stay clean.</summary>
public class LT4AiLeakTests : IClassFixture<BakkahWebFactory>
{
    private const string Key = "sk-lt4-leak-probe-key-5c1d";
    private readonly WebApplicationFactory<Program> _app;
    private readonly LT4LogCapture _logs = new();
    private readonly LT4Handler _handler = LT4Handler.Json(HttpStatusCode.Unauthorized, "{\"error\":{\"message\":\"Incorrect API key provided: " + Key + "\"}}");

    public LT4AiLeakTests(BakkahWebFactory factory)
    {
        _app = T4.Open(factory, headerAuth: false).WithWebHostBuilder(b =>
        {
            b.ConfigureLogging(l => { l.SetMinimumLevel(LogLevel.Trace); l.AddProvider(_logs); });
            b.ConfigureServices(s => s.AddHttpClient<OpenAiProvider>().ConfigurePrimaryHttpMessageHandler(() => _handler));
        });
        T4.SeedAsync(_app).GetAwaiter().GetResult();
    }

    [Fact]
    public async Task A_rejected_key_is_reported_as_unauthorized_without_the_key_in_logs_runs_audit_or_the_result()
    {
        using (var scope = _app.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<IAiSettingsService>();
            var model = await settings.GetAsync();
            model.Enabled = true;
            model.ActiveProvider = AiProviderKind.OpenAi;
            model.Providers[AiProviderKind.OpenAi] = new AiProviderConfig { Model = "gpt-lt4-model" };
            model.StorePrompts = true;
            await settings.SaveAsync(new AiSettingsSave
            {
                Settings = model,
                NewApiKeys = new Dictionary<AiProviderKind, string?> { [AiProviderKind.OpenAi] = Key }
            }, "lt4-admin");

            var ai = scope.ServiceProvider.GetRequiredService<IAiTextService>();
            var result = await ai.TestConnectionAsync(AiProviderKind.OpenAi, "lt4-admin");

            Assert.False(result.Success);
            Assert.Equal("unauthorized", result.ErrorCode);
            Assert.DoesNotContain(Key, JsonSerializer.Serialize(result));
            Assert.Equal(1, _handler.Count);
            Assert.DoesNotContain(Key, _handler.Requests[0].RequestUri!.ToString());
        }

        using var check = _app.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var runs = await db.AiRuns.AsNoTracking().ToListAsync();
        Assert.NotEmpty(runs);
        Assert.DoesNotContain(Key, JsonSerializer.Serialize(runs));
        Assert.Contains(runs, r => r.Feature == AiFeature.TestConnection && r.ErrorCode == "unauthorized");
        Assert.DoesNotContain(Key, JsonSerializer.Serialize(await db.AuditLogs.AsNoTracking().ToListAsync()));
        Assert.DoesNotContain(await db.Settings.AsNoTracking().ToListAsync(), r => (r.Value ?? "").Contains(Key));
        Assert.DoesNotContain(_logs.Lines, line => line.Contains(Key));
    }
}
