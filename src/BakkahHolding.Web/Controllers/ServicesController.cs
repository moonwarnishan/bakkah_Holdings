using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Marketplace;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Leads.Capture;
using BakkahHolding.Web.ViewModels.Marketplace;

namespace BakkahHolding.Web.Controllers;

/// <summary>
/// M6: public services marketplace. Browsing is anonymous. Requesting a service needs a signed-in customer
/// (anonymous visitors are sent to the login page and come back to the form): the request is tied to an account so
/// the customer can follow it, pay for it and cancel it.
/// </summary>
[Route("services")]
public class ServicesController : Controller
{
    private readonly IServiceCatalogService _catalog;
    private readonly IServiceRequestService _requests;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ILocalizer _l;
    private readonly ISiteSettings _site;
    private readonly ILeadCaptureService _leadCapture;

    public ServicesController(
        IServiceCatalogService catalog, IServiceRequestService requests, UserManager<ApplicationUser> users, ILocalizer localizer, ISiteSettings site,
        ILeadCaptureService leadCapture)
    {
        _site = site;
        _leadCapture = leadCapture;
        _catalog = catalog;
        _requests = requests;
        _users = users;
        _l = localizer;
    }

    // Public catalog pages: anonymous on purpose (marketing pages).
    [AllowAnonymous, HttpGet("")]
    public async Task<IActionResult> Index()
        => View(await _catalog.GetActiveCategoriesAsync());

    [AllowAnonymous, HttpGet("{categorySlug}")]
    public async Task<IActionResult> Category(string categorySlug)
    {
        var category = await _catalog.GetCategoryBySlugAsync(categorySlug);
        if (category == null) return NotFound();
        return View(category);
    }

    [AllowAnonymous, HttpGet("{categorySlug}/{itemSlug}")]
    public async Task<IActionResult> Details(string categorySlug, string itemSlug)
    {
        var item = await _catalog.GetItemBySlugAsync(categorySlug, itemSlug);
        if (item == null) return NotFound();
        return View(item);
    }

    [HttpGet("request/{serviceItemId:int}"), HasPermission(Permissions.Customer.ServiceRequests)]
    [ActionName("Request")]
    public async Task<IActionResult> NewRequest(int serviceItemId, int? propertyId)
    {
        var item = await FindItemAsync(serviceItemId);
        if (item == null) return NotFound();

        var form = new ServiceRequestForm { PropertyId = propertyId };
        var user = await _users.GetUserAsync(User);
        if (user != null)
        {
            form.ContactName = $"{user.FirstName} {user.LastName}".Trim();
            form.ContactEmail = user.Email;
            form.ContactPhone = user.PhoneNumber ?? "";
            form.Address = user.Address;
        }
        return View("Request", new ServiceRequestPageModel { Item = item, Form = form });
    }

    [HttpPost("request/{serviceItemId:int}"), ValidateAntiForgeryToken, HasPermission(Permissions.Customer.ServiceRequests)]
    [ActionName("Request")]
    public async Task<IActionResult> SubmitRequest(int serviceItemId, ServiceRequestForm form)
    {
        var item = await FindItemAsync(serviceItemId);
        if (item == null) return NotFound();
        var userId = User.UserId();
        if (userId == null) return Challenge();

        if (!ModelState.IsValid)
        {
            ModelState.LocalizeErrors(_l);
            return View("Request", new ServiceRequestPageModel { Item = item, Form = form });
        }

        // Price and status are decided by the server from the catalog; nothing price-related is read from the form.
        var result = await _requests.SubmitAsync(new SubmitServiceRequest(
            item.Id, userId, form.ContactName, form.ContactPhone, form.ContactEmail, form.Address,
            form.PropertyId, form.PreferredDate, form.Notes));

        if (!result.Success || result.Request == null)
        {
            ModelState.AddModelError(string.Empty, result.Error ?? _l["shared.error.generic"]);
            return View("Request", new ServiceRequestPageModel { Item = item, Form = form });
        }

        // The same request also becomes (or joins) a lead of this customer; never blocks the request itself.
        await _leadCapture.CaptureAsync(HttpContext, new LeadCaptureInput
        {
            SourceCode = LeadSourceCodes.WebsiteService,
            FormKey = "service-request",
            Interest = BakkahHolding.Domain.Enums.LeadInterestType.Service,
            Name = form.ContactName,
            Phone = form.ContactPhone,
            Email = form.ContactEmail,
            Message = form.Notes,
            ServiceItemId = item.Id,
            PropertyId = form.PropertyId,
            UserId = userId
        }, HttpContext.RequestAborted);

        TempData["Success"] = _l.Get("services.request.submitted", result.Request.ReferenceNo);

        // Fixed-price service: go straight to the payment page. Any problem falls back to the request page,
        // where the customer can retry or use a bank transfer.
        if (item.RequirePaymentOnRequest && result.Request.QuotedAmount is > 0)
        {
            var session = await _requests.StartPaymentAsync(result.Request.Id, userId);
            if (session.Success && Uri.TryCreate(session.RedirectUrl, UriKind.Absolute, out var url)
                && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
            {
                return Redirect(url.ToString());
            }
            TempData["Error"] = !(await _site.GetAsync()).Payment.GatewayConfigured
                ? _l["payments.error.gatewayOff"]
                : session.ExceedsGatewayCap
                ? _l["services.pay.exceedsCap"]
                : (string.IsNullOrWhiteSpace(session.Error) ? _l["services.pay.failed"] : session.Error);
        }

        return RedirectToAction("Details", "ServiceRequests", new { area = AppConstants.Areas.User, id = result.Request.Id });
    }

    private async Task<ServiceItem?> FindItemAsync(int id)
    {
        var item = await _catalog.GetItemAsync(id);
        return item is { IsActive: true, Category.IsActive: true } ? item : null;
    }
}
