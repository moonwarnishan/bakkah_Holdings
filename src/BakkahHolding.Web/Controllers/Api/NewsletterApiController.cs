using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Services.Leads.Capture;
using System.ComponentModel.DataAnnotations;

namespace BakkahHolding.Web.Controllers.Api;

[Route("api/[controller]")]
[ApiController]
// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class NewsletterApiController : ControllerBase
{
    private readonly INewsletterSubscriberService _newsletterSubscriberService;

    private readonly ILocalizer _l;
    private readonly IUnsubscribeTokenService _tokens;
    private readonly ILeadCaptureService _leadCapture;

    public NewsletterApiController(INewsletterSubscriberService newsletterSubscriberService, ILocalizer localizer, IUnsubscribeTokenService tokens, ILeadCaptureService leadCapture)
    {
        _tokens = tokens;
        _leadCapture = leadCapture;
        _l = localizer;
        _newsletterSubscriberService = newsletterSubscriberService;
    }

    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe([FromBody] NewsletterSubscribeRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return BadRequest(new { success = false, message = _l["public.js.emailInvalid"] });
        }

        // Validate email format
        var emailAttr = new EmailAddressAttribute();
        if (!emailAttr.IsValid(request.Email))
        {
            return BadRequest(new { success = false, message = _l["public.js.emailInvalid"] });
        }

        await _newsletterSubscriberService.SubscribeAsync(request.Email, request.Source);

        // One generic answer for every outcome (new, already subscribed, previously unsubscribed).
        return Ok(new { success = true, message = _l["public.newsletter.checkEmail"] });
    }

    /// <summary>Double opt-in confirmation link from the e-mail. Only a genuine, unexpired token subscribes the address.</summary>
    [HttpGet("confirm")]
    public async Task<IActionResult> Confirm([FromQuery] string? token)
    {
        var parsed = _tokens.ValidateConfirmation(token);
        var ok = parsed != null && await _newsletterSubscriberService.ConfirmSubscriptionAsync(parsed.Value.Email, parsed.Value.Source);
        if (ok)
        {
            // The confirmed address is a lead (source: newsletter). The confirmation click is the consent (double opt-in). Never blocks the page.
            await _leadCapture.CaptureAsync(HttpContext, new LeadCaptureInput
            {
                SourceCode = LeadSourceCodes.Newsletter,
                FormKey = "newsletter",
                Interest = BakkahHolding.Domain.Enums.LeadInterestType.Newsletter,
                Email = parsed!.Value.Email,
                ConsentPosted = true,
                ConsentTextOverride = "Subscribed to the newsletter and confirmed the address by email (double opt-in)."
            }, HttpContext.RequestAborted);
        }
        var msg = System.Net.WebUtility.HtmlEncode(_l[ok ? "public.newsletter.confirmed" : "public.newsletter.confirmInvalid"]);
        return Content("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>" + msg
            + "</title></head><body><p style=\"font-family:Poppins,Arial,sans-serif;text-align:center;margin-top:20vh\">" + msg + "</p></body></html>", "text/html");
    }

    /// <summary>
    /// Unsubscribe needs the signed token from the newsletter e-mail, so nobody can unsubscribe (or probe for)
    /// another person's address. The answer is identical for valid and invalid tokens.
    /// </summary>
    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe([FromBody] NewsletterSubscribeRequest request)
    {
        await TryUnsubscribeAsync(request?.Token);
        return Ok(new { success = true, message = _l["public.newsletter.unsubscribed"] });
    }

    [HttpGet("unsubscribe")]
    public async Task<IActionResult> UnsubscribeLink([FromQuery] string? token)
    {
        await TryUnsubscribeAsync(token);
        var msg = System.Net.WebUtility.HtmlEncode(_l["public.newsletter.unsubscribed"]);
        return Content("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>" + msg
            + "</title></head><body><p style=\"font-family:Poppins,Arial,sans-serif;text-align:center;margin-top:20vh\">" + msg + "</p></body></html>", "text/html");
    }

    private async Task TryUnsubscribeAsync(string? token)
    {
        var email = _tokens.Validate(token);
        if (email != null) await _newsletterSubscriberService.UnsubscribeAsync(email);
    }
}

public class NewsletterSubscribeRequest
{
    public string Email { get; set; } = string.Empty;
    public string? Source { get; set; }
    public string? Token { get; set; }
}
