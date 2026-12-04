using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Middleware;

/// <summary>
/// Warms per-request context so views can use synchronous accessors: site settings snapshot and the signed-in
/// user's permission set. Never fails the request: if the database is unavailable it logs and continues.
/// </summary>
public sealed class SiteContextMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<SiteContextMiddleware> _logger;

    public SiteContextMiddleware(RequestDelegate next, ILogger<SiteContextMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, ISiteSettings settings, IPermissionService permissions)
    {
        var path = context.Request.Path;
        var isAsset = Path.HasExtension(path.Value) || path.StartsWithSegments("/health") || path.StartsWithSegments("/lib");
        if (!isAsset)
        {
            try
            {
                await settings.GetAsync(context.RequestAborted);
                await permissions.PreloadAsync(context.User, context.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not preload site settings / permissions for this request.");
            }
        }

        await _next(context);
    }
}
