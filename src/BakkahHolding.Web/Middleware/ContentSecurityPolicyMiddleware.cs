using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Application.Settings;

namespace BakkahHolding.Web.Middleware;

/// <summary>
/// Generates the per-request CSP nonce (<c>HttpContext.Items["CSPNonce"]</c>, used by the nonce tag helper and the ThemeStyle
/// component) and adds the security headers. The Content-Security-Policy header itself is only sent when the configuration
/// key <c>Security:EnableCsp</c> is <c>true</c> (on by default; the owner can set it to false explicitly if a third-party
/// pixel needs it). The policy is built from the site settings (<see cref="ISiteSettings"/>): the public site origin, the
/// configured map embed host and the payment gateway hosts, so nothing about the brand is hardcoded.
/// Optional configuration: <c>Firebase:AuthDomain</c> (allowed as a frame source for sign-in).
/// </summary>
public class ContentSecurityPolicyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly bool _cspEnabled;
    private readonly string? _firebaseAuthDomain;

    public ContentSecurityPolicyMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        _cspEnabled = configuration.GetValue("Security:EnableCsp", true);
        var domain = configuration["Firebase:AuthDomain"];
        _firebaseAuthDomain = string.IsNullOrWhiteSpace(domain) ? null : domain.Trim();
    }

    public async Task InvokeAsync(HttpContext context, ISiteSettings siteSettings)
    {
        // Generate a unique nonce for this request
        var nonce = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
        context.Items["CSPNonce"] = nonce;

        var headers = context.Response.Headers;

        if (_cspEnabled && !headers.ContainsKey("Content-Security-Policy"))
        {
            headers.Append("Content-Security-Policy", BuildPolicy(nonce, siteSettings.Current, _firebaseAuthDomain));
        }

        // Additional security headers
        if (!headers.ContainsKey("X-Content-Type-Options"))
        {
            headers.Append("X-Content-Type-Options", "nosniff");
        }

        if (!headers.ContainsKey("X-Frame-Options"))
        {
            headers.Append("X-Frame-Options", "SAMEORIGIN");
        }

        if (!headers.ContainsKey("X-XSS-Protection"))
        {
            headers.Append("X-XSS-Protection", "1; mode=block");
        }

        if (!headers.ContainsKey("Referrer-Policy"))
        {
            headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
        }

        // Cross-Origin-Opener-Policy is intentionally not sent: when Meta's Event Setup Tool opens the site in a new tab
        // it would cut the tab off from Events Manager, and the browser default still lets the Firebase/Google popups talk back.

        if (!headers.ContainsKey("Permissions-Policy"))
        {
            headers.Append("Permissions-Policy", "accelerometer=(), camera=(), geolocation=(self), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()");
        }

        await _next(context);
    }

    /// <summary>The payment gateway hosts the browser is redirected to (sandbox and live).</summary>
    public static readonly string[] PaymentGatewayHosts =
    {
        "https://sandbox.sslcommerz.com", "https://securepay.sslcommerz.com"
    };

    /// <summary>Builds the policy text. Public so it can be unit tested.</summary>
    public static string BuildPolicy(string nonce, SiteSettingsModel site, string? firebaseAuthDomain = null)
    {
        // The site's own origin matters when the public address differs from the host serving the request (CDN, proxy).
        var siteOrigin = "";
        if (Uri.TryCreate(SiteBrand.BaseUrl(site), UriKind.Absolute, out var siteUri))
            siteOrigin = siteUri.GetLeftPart(UriPartial.Authority);

        var frames = new List<string>
        {
            "'self'", "https://www.youtube.com", "https://www.youtube-nocookie.com", "https://player.vimeo.com",
            "https://www.google.com", "https://maps.google.com", "https://accounts.google.com", "https://www.facebook.com",
            "https://www.googletagmanager.com"
        };
        if (Uri.TryCreate(site.Contact.MapEmbedUrl, UriKind.Absolute, out var mapUri) && mapUri.Scheme == Uri.UriSchemeHttps)
            frames.Add(mapUri.GetLeftPart(UriPartial.Authority));
        if (!string.IsNullOrEmpty(firebaseAuthDomain)) frames.Add("https://" + firebaseAuthDomain);

        // A redirect that follows a form post counts as a form submission, so the payment gateway must be allowed here.
        var formActions = new List<string> { "'self'", "https://www.facebook.com" };
        formActions.AddRange(PaymentGatewayHosts);

        var self = string.IsNullOrEmpty(siteOrigin) ? "'self'" : $"'self' {siteOrigin}";

        var directives = new List<string>
        {
            "default-src 'self'",
            $"script-src 'self' 'nonce-{nonce}' https://cdn.jsdelivr.net https://www.gstatic.com https://apis.google.com https://connect.facebook.net https://www.googletagmanager.com",
            "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net",
            "font-src 'self' https://cdn.jsdelivr.net data:",
            $"img-src {self} data: https:",
            $"connect-src {self} https://*.googleapis.com https://*.firebaseio.com https://identitytoolkit.googleapis.com https://securetoken.googleapis.com https://www.gstatic.com https://www.facebook.com https://connect.facebook.net https://www.googletagmanager.com https://*.google-analytics.com https://*.analytics.google.com",
            "frame-src " + string.Join(' ', frames.Distinct(StringComparer.OrdinalIgnoreCase)),
            "object-src 'none'",
            "base-uri 'self'",
            "form-action " + string.Join(' ', formActions),
            "frame-ancestors 'self'"
        };
        return string.Join("; ", directives);
    }
}

/// <summary>
/// Extension method to add CSP middleware to the pipeline
/// </summary>
public static class ContentSecurityPolicyMiddlewareExtensions
{
    public static IApplicationBuilder UseContentSecurityPolicy(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<ContentSecurityPolicyMiddleware>();
    }
}
