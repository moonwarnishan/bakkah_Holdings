using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Services.Leads.Capture;
using BakkahHolding.Web.ViewModels;

namespace BakkahHolding.Web.Controllers;

public class ContactController : Controller
{
    private readonly IContactService _contactService;
    private readonly IFAQService _faqService;
    private readonly IEmailValidationService _emailValidationService;
    private readonly IPropertyService _propertyService;
    private readonly ILocalizer _l;
    private readonly ILeadCaptureService _leadCapture;

    public ContactController(IContactService contactService, IFAQService faqService, IEmailValidationService emailValidationService,
        IPropertyService propertyService, ILocalizer localizer, ILeadCaptureService leadCapture)
    {
        _propertyService = propertyService;
        _leadCapture = leadCapture;
        _l = localizer;
        _contactService = contactService;
        _faqService = faqService;
        _emailValidationService = emailValidationService;
    }

    // Public by design: anyone may contact the company.
    [AllowAnonymous]
    public async Task<IActionResult> Index(string? subject = null)
    {
        if (subject?.Length > 200) subject = subject[..200];
        ViewBag.FAQs = await _faqService.GetActiveFAQsAsync();
        ViewBag.FAQCategories = await _faqService.GetActiveCategoriesAsync();
        return View(new ContactViewModel { Subject = subject });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("contact-form")]
    public async Task<IActionResult> SendAjax([FromForm] ContactViewModel model)
    {
        if (!ModelState.IsValid)
        {
            var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => _l[e.ErrorMessage]);
            return Json(new { success = false, message = string.Join(" ", errors) });
        }

        // Honeypot: bots fill the hidden field. Pretend it worked, store nothing.
        if (!string.IsNullOrWhiteSpace(model.Website))
            return Json(new { success = true, message = _l["public.contact.sent"] });

        if (!_emailValidationService.IsValidEmailFormat(model.Email) || _emailValidationService.IsDisposableEmail(model.Email))
            return Json(new { success = false, message = _l["public.contact.err.emailPermanent"] });

        var consentError = await _leadCapture.CheckConsentAsync(model.Consent, HttpContext.RequestAborted);
        if (consentError != null) return Json(new { success = false, message = _l[consentError] });

        var propertyId = await ValidPropertyIdAsync(model.PropertyId);

        var contact = new Contact
        {
            Name = model.Name,
            Email = model.Email,
            Phone = model.Phone,
            Subject = model.Subject,
            Message = model.Message,
            PropertyId = propertyId
        };

        await _contactService.SubmitContactAsync(contact);
        await CaptureLeadAsync(contact, model);
        return Json(new { success = true, message = _l["public.contact.sent"] });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("contact-form")]
    public async Task<IActionResult> Index(ContactViewModel model)
    {
        if (!string.IsNullOrWhiteSpace(model.Website))
        {
            // honeypot hit: show the success state without storing anything
            ModelState.Clear();
            model = new ContactViewModel { IsSuccess = true };
            ViewBag.FAQs = await _faqService.GetActiveFAQsAsync();
            ViewBag.FAQCategories = await _faqService.GetActiveCategoriesAsync();
            return View(model);
        }

        if (!ModelState.IsValid)
        {
            ViewBag.FAQs = await _faqService.GetActiveFAQsAsync();
            ViewBag.FAQCategories = await _faqService.GetActiveCategoriesAsync();
            return View(model);
        }

        if (!_emailValidationService.IsValidEmailFormat(model.Email) || _emailValidationService.IsDisposableEmail(model.Email))
        {
            ModelState.AddModelError("Email", "public.contact.err.emailPermanent");
            ViewBag.FAQs = await _faqService.GetActiveFAQsAsync();
            ViewBag.FAQCategories = await _faqService.GetActiveCategoriesAsync();
            return View(model);
        }

        var consentError = await _leadCapture.CheckConsentAsync(model.Consent, HttpContext.RequestAborted);
        if (consentError != null)
        {
            ModelState.AddModelError("Consent", consentError);
            ViewBag.FAQs = await _faqService.GetActiveFAQsAsync();
            ViewBag.FAQCategories = await _faqService.GetActiveCategoriesAsync();
            return View(model);
        }

        var contact = new Contact
        {
            Name = model.Name,
            Email = model.Email,
            Phone = model.Phone,
            Subject = model.Subject,
            Message = model.Message,
            PropertyId = await ValidPropertyIdAsync(model.PropertyId)
        };

        await _contactService.SubmitContactAsync(contact);
        await CaptureLeadAsync(contact, model);
        ModelState.Clear();
        model = new ContactViewModel { IsSuccess = true };

        ViewBag.FAQs = await _faqService.GetActiveFAQsAsync();
        ViewBag.FAQCategories = await _faqService.GetActiveCategoriesAsync();
        return View(model);
    }

    /// <summary>
    /// The lead is the system of record: the same submission creates the lead or is merged into the person's open lead (never a second
    /// one). The legacy Contact row stays for the inbox / reply thread. Never fails the visitor's request.
    /// </summary>
    private Task CaptureLeadAsync(Contact contact, ContactViewModel model)
    {
        var fromProperty = contact.PropertyId.HasValue;
        return _leadCapture.CaptureAsync(HttpContext, new LeadCaptureInput
        {
            SourceCode = fromProperty ? LeadSourceCodes.WebsiteProperty : LeadSourceCodes.WebsiteContact,
            FormKey = fromProperty ? "property-inquiry" : "contact",
            Interest = fromProperty ? LeadInterestType.Unknown : LeadInterestType.General,
            Name = contact.Name,
            Phone = contact.Phone,
            Email = contact.Email,
            Message = string.IsNullOrWhiteSpace(contact.Subject) ? contact.Message : contact.Subject + "\n" + contact.Message,
            PropertyId = contact.PropertyId,
            ConsentPosted = model.Consent,
            MarketingConsent = model.MarketingConsent,
            LegacyContactId = contact.Id
        }, HttpContext.RequestAborted);
    }

    /// <summary>Only keep a property id that exists (a bad id would break the foreign key).</summary>
    private async Task<int?> ValidPropertyIdAsync(int? propertyId)
    {
        if (!propertyId.HasValue || propertyId <= 0) return null;
        var property = await _propertyService.GetPropertyByIdAsync(propertyId.Value);
        return property == null ? null : propertyId;
    }
}
