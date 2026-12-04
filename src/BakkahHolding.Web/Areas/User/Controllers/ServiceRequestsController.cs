using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Marketplace;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Marketplace;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>
/// M6: "My service requests". Every read and write goes through the ownership-checked service methods
/// (ListForUserAsync / GetForUserAsync / user-id checks), so a customer can never see or change someone else's request.
/// </summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.ServiceRequests)]
public class ServiceRequestsController : Controller
{
    private readonly IServiceRequestService _requests;
    private readonly ISiteSettings _site;
    private readonly ILocalizer _l;

    public ServiceRequestsController(IServiceRequestService requests, ISiteSettings site, ILocalizer localizer)
    {
        _requests = requests;
        _site = site;
        _l = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();
        return View(await _requests.ListForUserAsync(userId));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();
        var request = await _requests.GetForUserAsync(id, userId);
        if (request == null) return NotFound();
        return View(await BuildModelAsync(request));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int id)
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();
        var result = await _requests.ConfirmAsync(id, userId, isAdmin: false);
        return Finish(id, result);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();
        var result = await _requests.CancelAsync(id, userId, isAdmin: false, reason);
        return Finish(id, result);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int id)
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();

        var session = await _requests.StartPaymentAsync(id, userId);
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
        return RedirectToAction(nameof(Details), new { id });
    }

    private IActionResult Finish(int id, ServiceRequestResult result)
    {
        if (result.Success) TempData["Success"] = _l["services.user.updated"];
        else TempData["Error"] = result.Error ?? _l["shared.error.generic"];
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<UserServiceRequestDetailsModel> BuildModelAsync(ServiceRequest r)
    {
        var settings = (await _site.GetAsync()).Payment;
        var amount = r.QuotedAmount ?? 0m;
        var open = r.Status is not (ServiceRequestStatus.Cancelled or ServiceRequestStatus.Rejected);
        var payable = !r.IsPaid && open && amount > 0;
        var withinCap = amount >= settings.MinGatewayAmount && amount <= settings.MaxGatewayAmount;

        return new UserServiceRequestDetailsModel
        {
            Request = r,
            CanPay = payable && settings.GatewayConfigured && withinCap,
            // Over the gateway cap (or gateway off): the customer is pointed to the manual bank transfer flow.
            BankTransferHint = payable && (!settings.GatewayConfigured || !withinCap),
            CanConfirm = r.Status == ServiceRequestStatus.Quoted && !(r.ServiceItem?.RequirePaymentOnRequest == true && !r.IsPaid),
            CanCancel = r.Status is ServiceRequestStatus.New or ServiceRequestStatus.Quoted
                or ServiceRequestStatus.Confirmed or ServiceRequestStatus.Assigned
        };
    }
}
