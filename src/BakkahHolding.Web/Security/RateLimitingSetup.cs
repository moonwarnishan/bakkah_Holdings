using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace BakkahHolding.Web.Security;

/// <summary>
/// Site-wide request throttling. Everything is keyed by client IP and configured with sliding
/// windows, so a single abusive client is cut off while normal visitors never notice.
///
/// Layers (all applied by the one global limiter, chosen from the request path/method):
///   general       every dynamic request                         default 300 / minute
///   auth          login, register, password reset, social login  default 10 / 5 minutes
///   public-form   anonymous writes (contact, newsletter, career) default 5 / 10 minutes
///   search        free-text property search API and listing     default 60 / minute
///   concurrency   whole-site cap on in-flight requests           default 200, queue 50
///
/// Static files, /health and the uploads folder are exempt. Named policies with the same
/// limits are also registered so controllers can opt in with [EnableRateLimiting("...")].
///
/// NOTE: this protects the application from being overwhelmed by abusive traffic that reaches
/// it. Volumetric DDoS (saturating the server's bandwidth) can only be absorbed in front of IIS
/// (Cloudflare, the host's firewall, IIS Dynamic IP Restrictions) - see the deployment notes.
/// </summary>
public static class RateLimitingSetup
{
    public const string AuthPolicy = "auth";
    public const string PublicFormPolicy = "public-form";
    public const string SearchPolicy = "search";
    public const string ContactFormPolicy = "contact-form"; // kept for existing [EnableRateLimiting] usages

    private static readonly string[] ExemptPrefixes =
    {
        "/health", "/css/", "/js/", "/lib/", "/images/", "/uploads/", "/fonts/", "/_framework/",
        "/favicon", "/site.webmanifest", "/robots.txt", "/sitemap"
    };

    private static readonly string[] AuthPrefixes =
    {
        "/identity/account/login", "/identity/account/register", "/identity/account/forgotpassword",
        "/identity/account/resetpassword", "/identity/account/resendemailconfirmation",
        "/api/firebaseauth/", "/account/login", "/account/register", "/account/forgotpassword",
        "/account/resetpassword", "/account/resendverification", "/account/checkemailexists",
        "/account/sendverificationreminder"
    };

    private static readonly string[] AuthProbePrefixes =
    {
        "/account/checkemailexists", "/account/checkemaildisposable"
    };

    private static readonly string[] PublicFormPrefixes =
    {
        "/contact/", "/api/newsletterapi/", "/consult", "/career/apply", "/career/details",
        "/testimonial/submit", "/faq/ask"
    };

    private static readonly string[] SearchPrefixes =
    {
        "/api/property/search", "/property/search"
    };

    public static IServiceCollection AddSiteRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("RateLimiting");
        var options = new RateLimitSettings
        {
            Enabled = section.GetValue("Enabled", true),
            GeneralPermitLimit = section.GetValue("General:PermitLimit", 300),
            GeneralWindowSeconds = section.GetValue("General:WindowSeconds", 60),
            AuthenticatedPermitLimit = section.GetValue("Authenticated:PermitLimit", 600),
            AuthPermitLimit = section.GetValue("Auth:PermitLimit", 40),
            AuthWindowSeconds = section.GetValue("Auth:WindowSeconds", 300),
            PublicFormPermitLimit = section.GetValue("PublicForm:PermitLimit", 5),
            PublicFormWindowSeconds = section.GetValue("PublicForm:WindowSeconds", 600),
            SearchPermitLimit = section.GetValue("Search:PermitLimit", 60),
            SearchWindowSeconds = section.GetValue("Search:WindowSeconds", 60),
            MaxConcurrentRequests = section.GetValue("Concurrency:PermitLimit", 200),
            ConcurrencyQueueLimit = section.GetValue("Concurrency:QueueLimit", 50)
        };

        services.AddSingleton(options);
        services.AddMemoryCache();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // ---- Global limiter: per-IP bucket chosen from the request, chained with a site-wide
            //      concurrency cap so a burst cannot exhaust the SQL connection pool / thread pool.
            var perClient = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                if (!options.Enabled || IsExempt(httpContext))
                {
                    return RateLimitPartition.GetNoLimiter("exempt");
                }

                var ip = ClientKey(httpContext);
                var path = httpContext.Request.Path.Value ?? string.Empty;
                var isWrite = HttpMethods.IsPost(httpContext.Request.Method)
                              || HttpMethods.IsPut(httpContext.Request.Method)
                              || HttpMethods.IsDelete(httpContext.Request.Method)
                              || HttpMethods.IsPatch(httpContext.Request.Method);

                // Login/register/reset POSTs, plus the email-existence probes (GET) that make
                // account enumeration cheap, all share one small per-IP budget.
                // Email-availability checks fire while people type: their own, larger budget so they
                // never use up the sign-up/login allowance (an office sharing one IP was locked out).
                if (StartsWithAny(path, AuthProbePrefixes))
                {
                    return Sliding($"probe:{ip}", options.AuthPermitLimit * 4, options.AuthWindowSeconds);
                }

                // Login/register/reset POSTs share a per-IP budget; per-account lockout (5 wrong
                // passwords -> 15 min) is what actually stops password guessing.
                if (isWrite && StartsWithAny(path, AuthPrefixes))
                {
                    return Sliding($"auth:{ip}", options.AuthPermitLimit, options.AuthWindowSeconds);
                }

                if (isWrite && StartsWithAny(path, PublicFormPrefixes))
                {
                    return Sliding($"form:{ip}", options.PublicFormPermitLimit, options.PublicFormWindowSeconds);
                }

                if (StartsWithAny(path, SearchPrefixes))
                {
                    return Sliding($"search:{ip}", options.SearchPermitLimit, options.SearchWindowSeconds);
                }

                var limit = httpContext.User?.Identity?.IsAuthenticated == true
                    ? options.AuthenticatedPermitLimit
                    : options.GeneralPermitLimit;

                return Sliding($"general:{ip}", limit, options.GeneralWindowSeconds);
            });

            var siteWide = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                if (!options.Enabled || IsExempt(httpContext))
                {
                    return RateLimitPartition.GetNoLimiter("exempt");
                }

                return RateLimitPartition.GetConcurrencyLimiter("site", _ => new ConcurrencyLimiterOptions
                {
                    PermitLimit = options.MaxConcurrentRequests,
                    QueueLimit = options.ConcurrencyQueueLimit,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                });
            });

            limiter.GlobalLimiter = PartitionedRateLimiter.CreateChained(perClient, siteWide);

            // ---- Named policies for explicit opt-in on controllers / pages.
            limiter.AddPolicy(AuthPolicy, httpContext =>
                Sliding($"auth-policy:{ClientKey(httpContext)}", options.AuthPermitLimit, options.AuthWindowSeconds));

            limiter.AddPolicy(PublicFormPolicy, httpContext =>
                Sliding($"form-policy:{ClientKey(httpContext)}", options.PublicFormPermitLimit, options.PublicFormWindowSeconds));

            limiter.AddPolicy(ContactFormPolicy, httpContext =>
                Sliding($"contact-policy:{ClientKey(httpContext)}", options.PublicFormPermitLimit, options.PublicFormWindowSeconds));

            limiter.AddPolicy(SearchPolicy, httpContext =>
                Sliding($"search-policy:{ClientKey(httpContext)}", options.SearchPermitLimit, options.SearchWindowSeconds));

            limiter.OnRejected = OnRejectedAsync;
        });

        return services;
    }

    private static RateLimitPartition<string> Sliding(string key, int permitLimit, int windowSeconds) =>
        RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromSeconds(windowSeconds),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true
        });

    private static bool IsExempt(HttpContext httpContext)
    {
        var path = httpContext.Request.Path.Value ?? string.Empty;
        return StartsWithAny(path, ExemptPrefixes);
    }

    private static bool StartsWithAny(string path, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The connection's remote address. IIS in-process hosting hands the real client address
    /// straight to Kestrel's feature set, so no forwarded-header parsing is needed here. If a
    /// reverse proxy / CDN is ever put in front of the site, enable UseForwardedHeaders and
    /// restrict KnownProxies, otherwise every visitor would share the proxy's bucket.
    /// </summary>
    private static string ClientKey(HttpContext httpContext)
    {
        var address = httpContext.Connection.RemoteIpAddress;
        if (address == null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        // Group IPv6 clients by /64 - a single home connection can rotate through a whole /64,
        // which would otherwise let it dodge the limiter.
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            for (var i = 8; i < bytes.Length; i++) bytes[i] = 0;
            address = new IPAddress(bytes);
        }

        return address.ToString();
    }

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;
        var response = httpContext.Response;

        var retryAfterSeconds = 60;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        }

        response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        response.Headers.CacheControl = "no-store";

        LogThrottled(httpContext, retryAfterSeconds);

        const string message = "Too many requests. Please wait a moment and try again.";
        var wantsJson = httpContext.Request.Path.StartsWithSegments("/api")
                        || httpContext.Request.Path.StartsWithSegments("/Contact/SendAjax")
                        || httpContext.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(httpContext.Request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

        if (wantsJson)
        {
            response.ContentType = "application/json";
            await response.WriteAsync(
                $"{{\"success\":false,\"message\":\"{message}\",\"retryAfterSeconds\":{retryAfterSeconds}}}", cancellationToken);
        }
        else
        {
            response.ContentType = "text/html; charset=utf-8";
            await response.WriteAsync(
                "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Too many requests</title></head>" +
                "<body style=\"font-family:sans-serif;max-width:32rem;margin:4rem auto;text-align:center;\">" +
                $"<h2>{message}</h2><p>Retry in about {retryAfterSeconds} seconds.</p>" +
                "<p><a href=\"/\">Back to home</a></p></body></html>",
                cancellationToken);
        }
    }

    /// <summary>
    /// One log line per client per minute. During a flood the limiter rejects thousands of requests
    /// a minute; logging each one would turn the protection into a disk-filling problem of its own.
    /// The memory cache is size-capped so the "already logged" set cannot grow without bound.
    /// </summary>
    private static void LogThrottled(HttpContext httpContext, int retryAfterSeconds)
    {
        var cache = httpContext.RequestServices.GetService<IMemoryCache>();
        var logger = httpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("RateLimiting");
        if (logger == null)
        {
            return;
        }

        var key = "ratelimit-logged:" + ClientKey(httpContext);
        if (cache != null && cache.TryGetValue(key, out _))
        {
            return;
        }

        cache?.Set(key, true, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1),
            Size = 1
        });

        logger.LogWarning("Rate limit hit by {Client} on {Method} {Path} (retry after {RetryAfter}s). Further hits from this client are not logged for 60s.",
            ClientKey(httpContext), httpContext.Request.Method, httpContext.Request.Path.Value, retryAfterSeconds);
    }
}

public sealed class RateLimitSettings
{
    public bool Enabled { get; init; } = true;
    public int GeneralPermitLimit { get; init; }
    public int GeneralWindowSeconds { get; init; }
    public int AuthenticatedPermitLimit { get; init; }
    public int AuthPermitLimit { get; init; }
    public int AuthWindowSeconds { get; init; }
    public int PublicFormPermitLimit { get; init; }
    public int PublicFormWindowSeconds { get; init; }
    public int SearchPermitLimit { get; init; }
    public int SearchWindowSeconds { get; init; }
    public int MaxConcurrentRequests { get; init; }
    public int ConcurrencyQueueLimit { get; init; }
}
