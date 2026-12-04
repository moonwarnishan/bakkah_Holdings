using Microsoft.AspNetCore.Diagnostics;

namespace BakkahHolding.Web.Middleware;

/// <summary>
/// Logs every unhandled request exception with the request path, method, query string and user,
/// then lets <c>UseExceptionHandler("/Home/Error")</c> render the normal error page.
/// Request bodies, cookies and headers are deliberately not logged.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var request = httpContext.Request;

        _logger.LogError(exception,
            "Unhandled exception for {Method} {Path}{QueryString} (user: {User}, trace: {TraceId})",
            request.Method,
            request.Path.Value,
            request.QueryString.HasValue ? request.QueryString.Value : string.Empty,
            httpContext.User?.Identity?.IsAuthenticated == true ? httpContext.User.Identity!.Name : "anonymous",
            httpContext.TraceIdentifier);

        // Returning false hands the request on to the configured error page.
        return ValueTask.FromResult(false);
    }
}
