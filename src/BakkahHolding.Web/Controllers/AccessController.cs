using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BakkahHolding.Web.Controllers;

/// <summary>
/// Branded 403 page. The application cookie's AccessDeniedPath points here, so a signed-in user without the
/// required permission always sees "You do not have permission to visit this page" with a real 403 status,
/// never a 404. Anonymous visitors are sent to the login page instead.
/// </summary>
public sealed class AccessController : Controller
{
    /// <summary>Public by design: it is the error page itself.</summary>
    [AllowAnonymous]
    [HttpGet("/access-denied")]
    public IActionResult Denied(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return Challenge(); // cookie scheme redirects to the login page
        }

        Response.StatusCode = StatusCodes.Status403Forbidden;
        ViewData["ReturnUrl"] = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return View("Denied");
    }
}
