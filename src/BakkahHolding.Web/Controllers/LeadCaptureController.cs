using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Leads.Capture;
using BakkahHolding.Web.ViewModels;

namespace BakkahHolding.Web.Controllers;

/// <summary>
/// Public lead capture endpoints (LM1). Anonymous by design: anyone may enquire. Every action is protected by antiforgery, the public
/// form rate limit, a honeypot field and the server-side consent rule. The source code and form key are fixed per endpoint (never
/// taken from the post). The visitor always sees the same thank-you: a duplicate is merged silently and never revealed.
/// </summary>
[AllowAnonymous]
public class LeadCaptureController : Controller
{
    private readonly ILeadCaptureService _capture;
    private readonly ILocalizer _l;

    public LeadCaptureController(ILeadCaptureService capture, ILocalizer localizer)
    {
        _capture = capture;
        _l = localizer;
    }

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting(RateLimitingSetup.PublicFormPolicy)]
    public Task<IActionResult> Property([FromForm] LeadCaptureForm form) =>
        HandleAsync(form, LeadSourceCodes.WebsiteProperty, "property-inquiry", LeadInterestType.Unknown, needsName: true);

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting(RateLimitingSetup.PublicFormPolicy)]
    public Task<IActionResult> Project([FromForm] LeadCaptureForm form) =>
        HandleAsync(form, LeadSourceCodes.WebsiteProject, "project-inquiry", LeadInterestType.Project, needsName: true);

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting(RateLimitingSetup.PublicFormPolicy)]
    public Task<IActionResult> Contact([FromForm] LeadCaptureForm form) =>
        HandleAsync(form, LeadSourceCodes.WebsiteContact, "contact", LeadInterestType.General, needsName: true);

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting(RateLimitingSetup.PublicFormPolicy)]
    public Task<IActionResult> Service([FromForm] LeadCaptureForm form) =>
        HandleAsync(form, LeadSourceCodes.WebsiteService, "service-request", LeadInterestType.Service, needsName: true);

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting(RateLimitingSetup.PublicFormPolicy)]
    public Task<IActionResult> BookingStart([FromForm] LeadCaptureForm form) =>
        HandleAsync(form, LeadSourceCodes.WebsiteBooking, "booking-start", LeadInterestType.Unknown, needsName: true);

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting(RateLimitingSetup.PublicFormPolicy)]
    public Task<IActionResult> Newsletter([FromForm] LeadCaptureForm form) =>
        HandleAsync(form, LeadSourceCodes.Newsletter, "newsletter", LeadInterestType.Newsletter, needsName: false);

    /// <summary>The same page for a new lead and for a duplicate.</summary>
    [HttpGet]
    public IActionResult Thanks(string? returnUrl = null)
    {
        ViewBag.BackUrl = this.SafeReturnUrl(returnUrl, "/");
        return View();
    }

    private async Task<IActionResult> HandleAsync(LeadCaptureForm form, string sourceCode, string formKey, LeadInterestType interest, bool needsName)
    {
        // Honeypot: bots fill the hidden field. Pretend it worked, store nothing.
        if (!string.IsNullOrWhiteSpace(form.Website)) return Succeeded(form);

        var error = Validate(form, needsName);
        if (error == null) error = await _capture.CheckConsentAsync(form.Consent, HttpContext.RequestAborted);
        if (error != null) return Failed(form, error);

        // Per-contact limit (on top of the per-IP policy): repeating the same phone / email many times cannot inflate a lead or
        // flood its owner. Over the limit the visitor still sees the normal thank-you; nothing more is stored.
        if (ContactThrottled(form)) return Succeeded(form);

        var result = await _capture.CaptureAsync(HttpContext, new LeadCaptureInput
        {
            SourceCode = sourceCode,
            FormKey = formKey,
            Interest = interest,
            Name = form.Name,
            Phone = form.Phone,
            Email = form.Email,
            Message = form.Message,
            PropertyId = form.PropertyId,
            ProjectId = form.ProjectId,
            ServiceItemId = form.ServiceItemId,
            ConsentPosted = form.Consent,
            MarketingConsent = form.MarketingConsent,
            UserId = User.Identity?.IsAuthenticated == true ? this.CurrentUserId() : null
        }, HttpContext.RequestAborted);

        // Only a rejection the visitor can fix is shown; a duplicate looks exactly like a new lead.
        if (result.Outcome == LeadSubmitOutcome.Rejected) return Failed(form, result.ErrorKey ?? "leads.err.saveConflict");
        return Succeeded(form);
    }

    private const int MaxPostsPerContactPerHour = 5;

    private bool ContactThrottled(LeadCaptureForm form)
    {
        var cache = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        var throttled = false;
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "-"; // keyed on (IP, contact): nobody can exhaust a victim's budget
        foreach (var key in new[]
        {
            LeadNormalizer.NormalizePhone(form.Phone) is { } p ? "leadcap:" + ip + ":p:" + p : null,
            LeadNormalizer.NormalizeEmail(form.Email) is { } e ? "leadcap:" + ip + ":e:" + e : null
        })
        {
            if (key == null) continue;
            var count = cache.GetOrCreate(key, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
                entry.Size = 1;
                return new int[1];
            })!;
            if (Interlocked.Increment(ref count[0]) > MaxPostsPerContactPerHour) throttled = true;
        }
        return throttled;
    }

    /// <summary>Server-side validation of the shape of the post. Returns a localizer key or null.</summary>
    private string? Validate(LeadCaptureForm form, bool needsName)
    {
        if (!ModelState.IsValid)
            return ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m) && _l.Exists(m))
                ?? "leads.capture.err.invalid";

        if (needsName && string.IsNullOrWhiteSpace(form.Name)) return "public.contact.err.nameRequired";

        var hasPhone = !string.IsNullOrWhiteSpace(form.Phone);
        var hasEmail = !string.IsNullOrWhiteSpace(form.Email);
        if (!hasPhone && !hasEmail) return "leads.err.noContact";
        if (hasPhone && LeadNormalizer.NormalizePhone(form.Phone) == null) return "public.contact.err.phoneInvalid";
        if (hasEmail && LeadNormalizer.NormalizeEmail(form.Email) == null) return "public.contact.err.emailInvalid";
        return null;
    }

    private bool IsAjax() =>
        string.Equals(Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase)
        || Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

    private IActionResult Succeeded(LeadCaptureForm form)
    {
        if (IsAjax()) return Json(new { success = true, message = _l["leads.capture.thanks"] });
        return RedirectToAction(nameof(Thanks), new { returnUrl = this.SafeReturnUrl(form.ReturnUrl, "/") });
    }

    private IActionResult Failed(LeadCaptureForm form, string errorKey)
    {
        var message = _l[errorKey];
        if (IsAjax()) return Json(new { success = false, message });
        TempData["Error"] = message;
        return LocalRedirect(this.SafeReturnUrl(form.ReturnUrl, "/"));
    }
}
