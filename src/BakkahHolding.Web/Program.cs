using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using BakkahHolding.Application;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.HealthChecks;
using BakkahHolding.Web.Middleware;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services;
using BakkahHolding.Web.Startup;
using BakkahHolding.Web.Modules;
using Serilog;
using Serilog.Events;

// ---------------------------------------------------------------------------------------------
// Logging bootstrap
//
// A rolling file logger is created before anything else so that an exception thrown while the
// host is being built (bad appsettings.json, missing connection string, DI registration error)
// still ends up in logs/app-<date>.log instead of vanishing. Once the host is built the logger
// is replaced by the fully configured one below (same folder, same file name pattern).
// ---------------------------------------------------------------------------------------------
const string LogOutputTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}";
const int LogRetainedDays = 14;
const long LogFileSizeLimitBytes = 50L * 1024 * 1024;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.File(
        Path.Combine(AppContext.BaseDirectory, "logs", "app-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: LogRetainedDays,
        fileSizeLimitBytes: LogFileSizeLimitBytes,
        rollOnFileSizeLimit: true,
        shared: true,
        outputTemplate: LogOutputTemplate)
    .CreateBootstrapLogger();

try
{
    Log.Information("BakkahHolding.Web starting (process {ProcessId})", Environment.ProcessId);

    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, configuration) =>
    {
        configuration
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            // A browser holding a session cookie from before a key change (redeploy, restore) logs
            // "Error unprotecting the session cookie" on EVERY request; the server just issues a
            // new session, so this is noise that buried real warnings (588 lines in one test run).
            .MinimumLevel.Override("Microsoft.AspNetCore.Session.SessionMiddleware", LogEventLevel.Error)
            .Enrich.FromLogContext()
            .ReadFrom.Services(services)
            .WriteTo.File(
                Path.Combine(context.HostingEnvironment.ContentRootPath, "logs", "app-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: LogRetainedDays,
                fileSizeLimitBytes: LogFileSizeLimitBytes,
                rollOnFileSizeLimit: true,
                shared: true,
                outputTemplate: LogOutputTemplate);

        if (context.HostingEnvironment.IsDevelopment())
        {
            configuration.WriteTo.Console(outputTemplate: LogOutputTemplate);
        }

        // An optional "Serilog" section in appsettings.json can override the defaults above
        // (for example to raise the level to Debug temporarily) without a code change.
        configuration.ReadFrom.Configuration(context.Configuration);
    }, preserveStaticLogger: true); // true: several hosts per process (integration tests) must not freeze the bootstrap logger twice

    // Cap file upload size (property listings can include several gallery images per request)
    const long MaxUploadRequestBytes = 100 * 1024 * 1024; // 100 MB per request
    builder.WebHost.ConfigureKestrel(options => { options.Limits.MaxRequestBodySize = MaxUploadRequestBytes; });
    // Under IIS in-process hosting the Kestrel limit above is ignored; this is the one that applies.
    builder.Services.Configure<IISServerOptions>(options => { options.MaxRequestBodySize = MaxUploadRequestBytes; });
    builder.Services.Configure<FormOptions>(options => { options.MultipartBodyLengthLimit = MaxUploadRequestBytes; });

    // Add services to the container.
    builder.Services.AddControllersWithViews(options =>
    {
        // Clamp page / pageSize arguments on every action (see PagingGuardFilter).
        options.Filters.Add<BakkahHolding.Web.Filters.PagingGuardFilter>();
        // Annotation messages are translation keys; swap them for the viewer's language.
        options.Filters.Add<BakkahHolding.Web.Filters.LocalizeModelStateFilter>();
    });
    builder.Services.AddSingleton<Microsoft.Extensions.Options.IConfigureOptions<Microsoft.AspNetCore.Mvc.MvcOptions>, BakkahHolding.Web.Filters.LocalizedModelBindingMessages>();

    // Several admin/account fetch() calls send the antiforgery token as a
    // "RequestVerificationToken" header instead of a form field (JSON bodies,
    // or requests with no form data at all) — without this, ValidateAntiForgeryToken
    // only looks at form fields and rejects those requests.
    builder.Services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");

    // Persist the Data Protection key ring next to the app. On shared IIS hosting the app pool
    // usually runs without a loaded user profile, so without this the keys are ephemeral and every
    // recycle invalidates all login cookies and antiforgery tokens. Falls back to the default
    // provider (with a logged warning) if the folder cannot be created.
    BakkahHolding.Infrastructure.Services.BusinessTime.Configure(builder.Configuration["Business:TimeZone"]);
    ConfigureDataProtection(builder);

    // Site-wide, per-IP request throttling plus a concurrency cap. Replaces the earlier
    // contact-form-only limiter (that policy name is still registered). Limits are tunable
    // through the optional "RateLimiting" section in appsettings.json - see RateLimitingSetup.
    builder.Services.AddSiteRateLimiting(builder.Configuration);

    // Abort requests that run longer than this so a slow client or a hung dependency cannot
    // pin worker threads indefinitely. Multipart uploads are exempted further down because
    // large galleries legitimately take longer on slow connections.
    builder.Services.AddRequestTimeouts(options =>
    {
        options.DefaultPolicy = new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("RequestTimeoutSeconds", 120)),
            TimeoutStatusCode = StatusCodes.Status503ServiceUnavailable
        };
    });

    builder.Services.AddSingleton<Ganss.Xss.HtmlSanitizer>();
    builder.Services.AddSingleton<BakkahHolding.Application.Interfaces.IUnsubscribeTokenService, BakkahHolding.Web.Services.UnsubscribeTokenService>();

    // Add HttpContextAccessor for CSP nonce tag helper
    builder.Services.AddHttpContextAccessor();

    // Add Infrastructure services (DbContext with connection resiliency, UnitOfWork)
    builder.Services.AddInfrastructureServices(builder.Configuration);

    // Add Application services
    builder.Services.AddApplicationServices();

    // Foundation: permission policies, localization, theme, module registrations (see docs/ARCHITECTURE.md)
    builder.Services.AddFoundationWebServices(builder.Configuration);

    // Add Email Service with SMTP settings from database
    builder.Services.AddScoped<IEmailService>(sp =>
    {
        var logger = sp.GetRequiredService<ILogger<EmailService>>();
        var dbContext = sp.GetRequiredService<ApplicationDbContext>();

        Func<Task<SmtpSettings>> getSmtpSettings = async () =>
        {
            var settings = await dbContext.Settings.Where(s => s.Key.StartsWith("smtp_")).ToListAsync();
            return new SmtpSettings
            {
                Host = settings.FirstOrDefault(s => s.Key == "smtp_host")?.Value ?? "",
                Port = int.TryParse(settings.FirstOrDefault(s => s.Key == "smtp_port")?.Value, out var port) ? port : 587,
                Username = settings.FirstOrDefault(s => s.Key == "smtp_username")?.Value ?? "",
                Password = settings.FirstOrDefault(s => s.Key == "smtp_password")?.Value ?? "",
                FromEmail = settings.FirstOrDefault(s => s.Key == "smtp_from_email")?.Value ?? "",
                FromName = settings.FirstOrDefault(s => s.Key == "smtp_from_name")?.Value ?? "Bakkah Holding Ltd",
                EnableSsl = settings.FirstOrDefault(s => s.Key == "smtp_enable_ssl")?.Value?.ToLower() != "false"
            };
        };

        return new EmailService(logger, getSmtpSettings, sp.GetService<ISiteSettings>(), sp.GetService<ISecretProtector>());
    });

    // Add distributed memory cache and session for impersonation
    builder.Services.AddDistributedMemoryCache();
    builder.Services.AddSession(options =>
    {
        options.IdleTimeout = TimeSpan.FromMinutes(30);
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
    });

    // Add Identity
    builder.Services.AddDefaultIdentity<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredLength = 10;

        // Brute-force protection: 5 wrong passwords lock the account for 15 minutes.
        // (The Identity login page used to call PasswordSignInAsync with lockoutOnFailure: false,
        // which silently disabled this - it now passes true.)
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager<AuditingSignInManager>();

    // Picks up visitors' email answers to contact replies (when IMAP is enabled in settings).
    builder.Services.AddHostedService<BakkahHolding.Web.Services.ContactInboxPollingService>();
    builder.Services.AddHostedService<BakkahHolding.Web.Services.ThumbnailBackfillService>();

    // Cookie expiry: Remember Me = 30 days, normal session = 4 days
    builder.Services.ConfigureApplicationCookie(options =>
    {
        options.ExpireTimeSpan = TimeSpan.FromDays(4);
        options.SlidingExpiration = true;
        // Signed-in users without permission get the branded 403 page (real 403 status), never a 404.
        options.AccessDeniedPath = FoundationServiceExtensions.AccessDeniedPath;
        // fetch/XHR callers get a bare 401/403 instead of a redirect to an HTML page.
        static bool IsAjax(Microsoft.AspNetCore.Http.HttpRequest r) =>
            string.Equals(r.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase)
            || r.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase)
            || r.Path.StartsWithSegments("/api");
        options.Events.OnRedirectToAccessDenied = ctx =>
        {
            if (IsAjax(ctx.Request)) { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; }
            ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToLogin = ctx =>
        {
            if (IsAjax(ctx.Request)) { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; }
            ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnSigningIn = context =>
        {
            if (context.Properties.IsPersistent)
            {
                context.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30);
            }
            return Task.CompletedTask;
        };
    });

    // Firebase Admin SDK is initialised lazily on first use (social login) instead of at
    // start-up, so a bad/missing Firebase:Admin configuration can no longer stop the site.
    builder.Services.AddSingleton<FirebaseAdminService>();

    // Database migrations + seeding run in the background after the host has started.
    // See DatabaseInitializerHostedService for why this is no longer done inline.
    builder.Services.AddSingleton<DatabaseInitializationState>();
    builder.Services.AddHostedService<DatabaseInitializerHostedService>();

    // Log every unhandled exception with request details before the error page is shown.
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

    // Server-side output cache for anonymous, user-agnostic responses (sitemaps, search API).
    builder.Services.AddOutputCache();

    // Brotli/Gzip for HTML, CSS, JS, JSON and SVG (nothing was compressed before: the homepage alone
    // is ~225 KB of HTML plus ~600 KB of CSS). "Fastest" keeps CPU low on the shared IIS pool; images
    // are already-compressed formats and are not in the MIME list.
    builder.Services.AddResponseCompression(options =>
    {
        options.EnableForHttps = true;
        options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
        options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
        options.MimeTypes = Microsoft.AspNetCore.ResponseCompression.ResponseCompressionDefaults.MimeTypes
            .Concat(new[] { "image/svg+xml", "application/manifest+json", "application/xml" });
    });
    builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(
        o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
    builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(
        o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

    builder.Services.AddHsts(options =>
    {
        options.MaxAge = TimeSpan.FromDays(30);
        options.IncludeSubDomains = false;
        options.Preload = false;
    });

    // /health for uptime monitoring: database connectivity + background initialization outcome.
    builder.Services.AddHealthChecks()
        .AddCheck<DatabaseHealthCheck>("database", failureStatus: HealthStatus.Unhealthy, tags: new[] { "ready" })
        .AddCheck<DatabaseInitializationHealthCheck>("database-initialization", failureStatus: HealthStatus.Degraded, tags: new[] { "ready" });

    var app = builder.Build();

    if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing")
        && string.Equals(builder.Configuration["AllowedHosts"]?.Trim(), "*", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("AllowedHosts must list the real public host names in production (host-header poisoning protection).");
    }

    // Configure the HTTP request pipeline.
    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler("/Home/Error");

        // The site is only reachable over HTTPS (web.config issues a permanent redirect), so tell
        // browsers to stop trying plain HTTP at all. 30 days keeps a rollback cheap if ever needed.
        app.UseHsts();
    }

    // Before static files and MVC so both pages and wwwroot css/js are compressed.
    app.UseResponseCompression();

    // Friendly 404 page for people browsing to a URL that does not exist. Only for page
    // requests: files (missing images etc.), API calls and AJAX keep their plain 404.
    app.UseWhen(
        ctx => HttpMethods.IsGet(ctx.Request.Method)
               && !Path.HasExtension(ctx.Request.Path.Value)
               && !ctx.Request.Path.StartsWithSegments("/api")
               && !ctx.Request.Path.StartsWithSegments("/health")
               && ctx.Request.Headers.XRequestedWith != "XMLHttpRequest"
               && ctx.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase),
        branch => branch.UseStatusCodePagesWithReExecute("/not-found", "?code={0}"));

    // Disable HTTPS redirection for Docker - only redirect in Development
    if (app.Environment.IsDevelopment())
    {
        app.UseHttpsRedirection();
    }

    // /uploads holds job applicants' CVs and agent applicants' national ID / licence / proof-of-address
    // files: private documents that only permitted staff open (Careers > Application, Agent Requests). Static
    // files run before UseAuthentication, so authenticate here: anonymous callers get 404, signed-in users
    // without the matching permission get 403. The role-permission system decides (SuperAdmin passes).
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/uploads"))
        {
            var auth = await context.AuthenticateAsync();
            if (!auth.Succeeded || auth.Principal == null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            var permission = UploadPermissions.RequiredFor(context.Request.Path);
            var permissions = context.RequestServices.GetRequiredService<IPermissionService>();
            if (permission == null || !await permissions.HasPermissionAsync(auth.Principal, permission))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
        await next(context);
    });

    // Serve static files from wwwroot (images, css, js, etc.).
    // Anything under /uploads was put there by a visitor (CVs, agent documents). Serve it as a
    // download with sniffing disabled so an uploaded .html/.svg can never execute as a page on
    // this origin. Unknown extensions (e.g. .aspx) are not served at all (ServeUnknownFileTypes
    // is false), and web.config additionally blocks script extensions at the IIS layer.
    app.UseStaticFiles(new StaticFileOptions
    {
        OnPrepareResponse = ctx =>
        {
            var path = ctx.Context.Request.Path;
            var headers = ctx.Context.Response.Headers;

            if (path.StartsWithSegments("/uploads"))
            {
                headers.ContentDisposition = "attachment";
                headers.XContentTypeOptions = "nosniff";
                headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                headers.CacheControl = "private, max-age=0, no-cache";
                return;
            }

            // Admin-uploaded brand assets (logos, favicon): never let an SVG run script in the site origin.
            if (path.StartsWithSegments("/images/brand/uploads"))
            {
                headers.XContentTypeOptions = "nosniff";
                headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
                headers.CacheControl = "public, max-age=604800";
                return;
            }

            // Browser caching for site assets. Property/blog/agent images are GUID-named and never
            // change once written; library files change only with a deploy; site.css/site.js carry
            // a version hash (asp-append-version). Caching them cuts most repeat-visit requests.
            if (path.StartsWithSegments("/images") || path.StartsWithSegments("/lib"))
            {
                headers.CacheControl = "public, max-age=604800"; // 7 days
            }
            else if (path.StartsWithSegments("/css") || path.StartsWithSegments("/js"))
            {
                headers.CacheControl = "public, max-age=86400"; // 1 day
            }
        }
    });

    // One summary line per request, but only for failures and slow requests so the log stays
    // readable: 5xx / exceptions -> Error, 4xx (except plain 404s, which bots generate by the
    // thousand and IIS already logs) or > 3 s -> Warning, everything else -> Debug (below the
    // configured minimum level, therefore dropped).
    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = (httpContext, elapsedMs, exception) =>
        {
            var status = httpContext.Response.StatusCode;
            if (exception != null || status >= 500) return LogEventLevel.Error;
            if ((status >= 400 && status != StatusCodes.Status404NotFound) || elapsedMs > 3000) return LogEventLevel.Warning;
            return LogEventLevel.Debug;
        };
    });

    // Add Content Security Policy headers
    app.UseContentSecurityPolicy();

    app.UseRouting();

    // Order matters: the limiter runs before authentication so unauthenticated floods are
    // rejected as cheaply as possible, and before request timeouts so rejected requests never
    // start a timer.
    app.UseRateLimiter();

    app.UseOutputCache();

    app.UseRequestTimeouts();

    // Multipart uploads (property galleries, blog images, CVs) may legitimately exceed the
    // default request timeout on slow connections. Everything else keeps the timeout.
    app.Use(async (context, next) =>
    {
        if (context.Request.HasFormContentType
            && context.Request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true)
        {
            context.Features.Get<IHttpRequestTimeoutFeature>()?.DisableTimeout();
        }

        await next(context);
    });

    app.UseFoundationLocalization();

    app.UseAuthentication();

    // Stock Identity pages that throw when opened outside their flow (no 2FA sign-in in progress / 2FA not enabled): send the visitor
    // to a sensible page instead of a 500.
    app.Use(async (context, next) =>
    {
        if (HttpMethods.IsGet(context.Request.Method))
        {
            var path = context.Request.Path.Value ?? "";
            if ((path.Equals("/Identity/Account/LoginWith2fa", StringComparison.OrdinalIgnoreCase)
                 || path.Equals("/Identity/Account/LoginWithRecoveryCode", StringComparison.OrdinalIgnoreCase))
                && !context.Request.Cookies.ContainsKey("Identity.TwoFactorUserId"))
            {
                context.Response.Redirect("/Identity/Account/Login");
                return;
            }
            if (path.Equals("/Identity/Account/Manage/Disable2fa", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/Identity/Account/Manage/GenerateRecoveryCodes", StringComparison.OrdinalIgnoreCase))
            {
                var users = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
                var current = context.User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(context.User) : null;
                if (current != null && !await users.GetTwoFactorEnabledAsync(current))
                {
                    context.Response.Redirect("/User/Dashboard/Profile");
                    return;
                }
            }
        }
        await next(context);
    });

    // Warms site settings + the user's permission set so views can use synchronous accessors.
    app.UseSiteContext();
    app.UseAuthorization();

    app.UseSession();

    app.MapStaticAssets();

    // Health endpoints (anonymous, never rate limited, never cached).
    //   /health       -> runs all checks; 200 when Healthy/Degraded, 503 when Unhealthy
    //   /health/live  -> process is up and serving requests (no dependency checks)
    app.MapHealthChecks("/health", new HealthCheckOptions
    {
        ResponseWriter = HealthResponseWriter.WriteAsync,
        AllowCachingResponses = false
    }).AllowAnonymous().DisableRateLimiting();

    app.MapHealthChecks("/health/live", new HealthCheckOptions
    {
        Predicate = _ => false,
        ResponseWriter = HealthResponseWriter.WriteAsync,
        AllowCachingResponses = false
    }).AllowAnonymous().DisableRateLimiting();

    // Area routes for Admin and User panels
    app.MapControllerRoute(
        name: "areas",
        pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");

    app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
        .WithStaticAssets();

    app.MapRazorPages();

    Log.Information("BakkahHolding.Web started in {Environment} mode (content root: {ContentRoot})",
        app.Environment.EnvironmentName, app.Environment.ContentRootPath);

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    // HostAbortedException is thrown by the EF Core design-time tools (dotnet ef ...) on purpose
    // and must not be reported as a start-up failure.
    Log.Fatal(ex, "BakkahHolding.Web terminated unexpectedly during start-up");
    throw;
}
finally
{
    Log.Information("BakkahHolding.Web shutting down");
    Log.CloseAndFlush();
}

static void ConfigureDataProtection(WebApplicationBuilder builder)
{
    var dataProtection = builder.Services.AddDataProtection().SetApplicationName("BakkahHolding");

    try
    {
        // Security:KeysPath should point outside the deployable folder in production (and be backed up): the
        // key ring decrypts the stored gateway password and the auth cookies.
        var configured = builder.Configuration["Security:KeysPath"];
        var keysDirectory = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(builder.Environment.ContentRootPath, "DataProtection-Keys")
            : configured.Trim();
        Directory.CreateDirectory(keysDirectory);
        dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
        // Encrypt the key ring at rest where the platform supports it (never prints or logs key material).
        if (OperatingSystem.IsWindows() && builder.Configuration.GetValue("Security:ProtectKeysWithDpapi", true))
            dataProtection.ProtectKeysWithDpapi();
    }
    catch (Exception ex)
    {
        Log.Warning(ex,
            "Could not use the DataProtection-Keys folder in the content root; falling back to the default key store. Logins may be invalidated on every app pool recycle.");
    }
}

// Entry point type for WebApplicationFactory in the test project.
public partial class Program { }
