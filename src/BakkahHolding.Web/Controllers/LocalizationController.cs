using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Web.Localization;

namespace BakkahHolding.Web.Controllers;

/// <summary>Language switch: /Localization/Set?culture=bn&amp;returnUrl=/Property</summary>
public sealed class LocalizationController : Controller
{
    /// <summary>Public: anyone may pick a language (AllowAnonymous is deliberate).</summary>
    [AllowAnonymous]
    [HttpGet("/Localization/Set")]
    public IActionResult Set(string? culture, string? returnUrl)
    {
        var selected = LocalizationStore.SupportedCultures.FirstOrDefault(c => string.Equals(c, culture, StringComparison.OrdinalIgnoreCase)) ?? "en";

        Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(selected)),
            new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1),
                IsEssential = true,
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                Path = "/"
            });

        // Only ever redirect to a local URL (open-redirect protection).
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return LocalRedirect("/");
    }
}
