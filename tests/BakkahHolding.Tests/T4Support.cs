using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Tests;

/// <summary>Test authentication: the X-Test-User header is the user id. Roles and permissions come from the database.</summary>
public sealed class T4HeaderAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string Scheme = "T4Header";

    public T4HeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-User", out var user) || string.IsNullOrWhiteSpace(user))
            return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.ToString()),
            new Claim(ClaimTypes.Name, user.ToString()),
        }, Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
    }
}

/// <summary>Shared helpers of the T4 test classes.</summary>
internal static class T4
{
    public static readonly string[] PublicPages =
    {
        "/", "/Property", "/Blog", "/Contact", "/FAQ", "/Agents", "/Career", "/Testimonial", "/Project",
        "/team", "/services",
        "/Identity/Account/Login", "/Identity/Account/Register", "/Identity/Account/ForgotPassword"
    };

    /// <summary>Test host with no rate limiting (hundreds of requests come from one client address).</summary>
    public static WebApplicationFactory<Program> Open(BakkahWebFactory baseFactory, bool headerAuth)
    {
        return baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:Enabled", "false");
            if (headerAuth)
            {
                b.ConfigureServices(services =>
                    services.AddAuthentication(T4HeaderAuthHandler.Scheme)
                        .AddScheme<AuthenticationSchemeOptions, T4HeaderAuthHandler>(T4HeaderAuthHandler.Scheme, _ => { }));
            }
        });
    }

    public static async Task SeedAsync(WebApplicationFactory<Program> app) =>
        await DataSeeder.SeedDataAsync(app.Services, runMigrations: false, runSeeding: true);

    public static HttpClient Client(WebApplicationFactory<Program> app, string? userId = null, string? culture = null, string? theme = null)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (userId != null) client.DefaultRequestHeaders.Add("X-Test-User", userId);
        var cookies = new List<string>();
        if (culture != null) cookies.Add($".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        if (theme != null) cookies.Add($"bk-theme={theme}");
        if (cookies.Count > 0) client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies));
        return client;
    }

    public sealed record RouteInfo(string Url, bool RequiresPermission, bool AllowsAnonymous);

    /// <summary>Every GET-able controller action of an area, as a concrete URL (route values replaced by "1").</summary>
    public static List<RouteInfo> AreaRoutes(IServiceProvider services, string area)
    {
        var provider = services.GetRequiredService<IActionDescriptorCollectionProvider>();
        var result = new Dictionary<string, RouteInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var d in provider.ActionDescriptors.Items.OfType<ControllerActionDescriptor>())
        {
            if (!d.RouteValues.TryGetValue("area", out var a) || !string.Equals(a, area, StringComparison.OrdinalIgnoreCase)) continue;

            var methods = d.ActionConstraints?.OfType<Microsoft.AspNetCore.Mvc.ActionConstraints.HttpMethodActionConstraint>()
                .SelectMany(c => c.HttpMethods).ToList() ?? new List<string>();
            if (methods.Count > 0 && !methods.Contains("GET", StringComparer.OrdinalIgnoreCase)) continue;

            string url;
            var template = d.AttributeRouteInfo?.Template;
            if (string.IsNullOrEmpty(template))
            {
                var controller = d.ControllerName;
                var action = d.ActionName;
                url = $"/{area}/{controller}/{action}";
            }
            else
            {
                template = template.TrimStart('~', '/');
                var skip = false;
                url = "/" + Regex.Replace(template, @"\{\*?([^}:?]+)(:[^}?]*)?\??\}", m =>
                {
                    var constraint = m.Groups[2].Value;
                    if (constraint.Length > 0 && constraint != ":int") skip = true;
                    return "1";
                });
                if (skip) continue;
            }

            var requiresPermission = d.EndpointMetadata.OfType<HasPermissionAttribute>().Any();
            var allowsAnonymous = d.EndpointMetadata.OfType<IAllowAnonymous>().Any();
            result[url] = new RouteInfo(url, requiresPermission, allowsAnonymous);
        }
        return result.Values.OrderBy(r => r.Url, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string Between(string html, string startMarker, string endMarker)
    {
        var s = html.IndexOf(startMarker, StringComparison.Ordinal);
        if (s < 0) return "";
        var e = html.IndexOf(endMarker, s, StringComparison.Ordinal);
        return e < 0 ? html[s..] : html[s..e];
    }
}
