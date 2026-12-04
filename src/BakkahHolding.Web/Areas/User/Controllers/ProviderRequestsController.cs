using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Marketplace;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Marketplace;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>
/// M6: provider dashboard. A provider only ever sees requests assigned to them: the list is filtered by their user id
/// and Details / Update re-check the assignment on the server (no IDOR).
/// </summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Services.Handle)]
public class ProviderRequestsController : Controller
{
    private readonly IServiceRequestService _requests;
    private readonly ILocalizer _l;

    public ProviderRequestsController(IServiceRequestService requests, ILocalizer localizer)
    {
        _requests = requests;
        _l = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index(ServiceRequestStatus? status, int page = 1)
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();
        var result = await _requests.ListForProviderAsync(userId, status, page, AppConstants.Pagination.DefaultPageSize);
        return View(new ProviderRequestsIndexModel { Page = result, Status = status });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();
        var request = await _requests.GetAsync(id);
        // Not assigned to this provider = same answer as "does not exist".
        if (request == null || request.AssignedProviderUserId != userId) return NotFound();
        return View(request);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, ServiceRequestStatus status, string? notes)
    {
        var userId = User.UserId();
        if (userId == null) return Challenge();
        if (notes is { Length: > 1000 }) notes = notes[..1000];

        var result = await _requests.UpdateByProviderAsync(id, userId, status, notes);
        if (result.Success)
        {
            TempData["Success"] = _l["services.provider.updated"];
            // Not blocked (the customer may legitimately pay after the work), but never silent.
            if (status == ServiceRequestStatus.Completed && result.Request is { IsPaid: false, QuotedAmount: > 0 })
                TempData["Warning"] = _l["services.provider.completedUnpaid"];
        }
        else TempData["Error"] = result.Error ?? _l["shared.error.generic"];
        return RedirectToAction(nameof(Details), new { id });
    }
}
