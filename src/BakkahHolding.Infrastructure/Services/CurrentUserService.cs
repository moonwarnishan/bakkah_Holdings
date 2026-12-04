using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Infrastructure.Services;

/// <summary>
/// Reads the current request's user and connection details. Singleton-safe: every property reads
/// from IHttpContextAccessor at the moment it is called.
/// </summary>
public sealed class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _accessor;

    public CurrentUserService(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    private HttpContext? Context => _accessor.HttpContext;
    private ClaimsPrincipal? Principal => Context?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public string? UserId => IsAuthenticated ? Principal!.FindFirstValue(ClaimTypes.NameIdentifier) : null;

    public string? UserName => IsAuthenticated ? Principal!.Identity!.Name : null;

    public string? Email => IsAuthenticated ? Principal!.FindFirstValue(ClaimTypes.Email) ?? Principal!.Identity!.Name : null;

    public IReadOnlyList<string> Roles => IsAuthenticated
        ? Principal!.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct().ToList()
        : Array.Empty<string>();

    public string? ImpersonatorEmail
    {
        get
        {
            try
            {
                // Session is only available after UseSession(); outside of it the property throws.
                var session = Context?.Session;
                return session != null && session.GetString("IsImpersonating") == "true"
                    ? session.GetString("OriginalUserEmail")
                    : null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }

    public string? IpAddress => Context?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => Context?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    public string? HttpMethod => Context?.Request.Method;

    public string? RequestPath => Context == null ? null : $"{Context.Request.Path}{Context.Request.QueryString}";
}
