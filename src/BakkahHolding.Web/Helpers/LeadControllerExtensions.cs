using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Helpers;

/// <summary>
/// FOUNDATION-OWNED helpers for lead controllers and view components. Every lead controller action obtains its
/// LeadScope here and passes it to the services (no lead query without a scope).
/// </summary>
public static class LeadControllerExtensions
{
    private const string ScopeKey = "Leads.Scope";

    /// <summary>The signed-in user's id (never null for actions protected by [HasPermission]).</summary>
    public static string CurrentUserId(this ControllerBase controller) =>
        controller.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    public static string CurrentUserId(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    /// <summary>Resolves (once per request) the visibility scope of the signed-in user through ILeadVisibility.</summary>
    public static Task<LeadScope> GetLeadScopeAsync(this ControllerBase controller, CancellationToken ct = default) =>
        GetLeadScopeAsync(controller.HttpContext, controller.User, ct);

    public static async Task<LeadScope> GetLeadScopeAsync(this HttpContext http, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (http.Items[ScopeKey] is LeadScope cached) return cached;
        var userId = user.CurrentUserId();
        var visibility = (ILeadVisibility)http.RequestServices.GetService(typeof(ILeadVisibility))!;
        var scope = string.IsNullOrEmpty(userId) ? LeadScope.None(string.Empty) : await visibility.GetScopeAsync(userId, ct);
        http.Items[ScopeKey] = scope;
        return scope;
    }

    /// <summary>Open redirect guard for returnUrl values posted by lead forms: only local URLs, else the fallback.</summary>
    public static string SafeReturnUrl(this ControllerBase controller, string? returnUrl, string fallback) =>
        !string.IsNullOrEmpty(returnUrl) && controller.Url.IsLocalUrl(returnUrl) ? returnUrl : fallback;
}
