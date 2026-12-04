using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Marketplace;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Marketplace;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>M6: admin screens for the service request lifecycle (list, details, quote, confirm, assign, reject, cancel).</summary>
[Area(AppConstants.Areas.Admin)]
public class ServiceRequestsController : Controller
{
    private readonly IServiceRequestService _requests;
    private readonly IServiceCatalogService _catalog;
    private readonly IAuditLogService _audit;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IPermissionService _permissions;
    private readonly ILocalizer _l;

    public ServiceRequestsController(
        IServiceRequestService requests, IServiceCatalogService catalog, IAuditLogService audit,
        UserManager<ApplicationUser> users, IPermissionService permissions, ILocalizer localizer)
    {
        _requests = requests;
        _catalog = catalog;
        _audit = audit;
        _users = users;
        _permissions = permissions;
        _l = localizer;
    }

    [HttpGet, HasPermission(Permissions.Services.Requests, Permissions.Services.Assign)]
    public async Task<IActionResult> Index(ServiceRequestStatus? status, int? categoryId, string? q, int page = 1)
    {
        var result = await _requests.SearchAsync(new ServiceRequestSearch(
            Status: status, CategoryId: categoryId, Query: q, Page: page, PageSize: AppConstants.Pagination.DefaultPageSize));
        return View(new ServiceRequestsIndexModel
        {
            Page = result,
            Categories = await _catalog.GetAllCategoriesAsync(),
            Status = status,
            CategoryId = categoryId,
            Query = q
        });
    }

    [HttpGet, HasPermission(Permissions.Services.Requests, Permissions.Services.Assign)]
    public async Task<IActionResult> Details(int id)
    {
        var request = await _requests.GetAsync(id);
        if (request == null) return NotFound();

        var model = new AdminServiceRequestDetailsModel { Request = request };
        if (!string.IsNullOrEmpty(request.AssignedProviderUserId))
        {
            var provider = await _users.FindByIdAsync(request.AssignedProviderUserId);
            if (provider != null)
            {
                var fullName = $"{provider.FirstName} {provider.LastName}".Trim();
                model.AssignedProviderName = fullName.Length > 0 ? fullName : provider.Email;
            }
        }
        var customer = await _users.FindByIdAsync(request.UserId);
        model.CustomerAccountEmail = customer?.Email;
        if (await _permissions.HasPermissionAsync(User, Permissions.Services.Assign))
            model.Providers = await _requests.GetProviderOptionsAsync();
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Services.Requests)]
    public async Task<IActionResult> Quote(int id, decimal amount)
    {
        var result = await _requests.QuoteAsync(id, amount, User.UserId() ?? "");
        return await FinishAsync(id, result, "Quote", $"Service request quoted {amount:0.00}");
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Services.Requests)]
    public async Task<IActionResult> Confirm(int id)
    {
        var result = await _requests.ConfirmAsync(id, User.UserId() ?? "", isAdmin: true);
        return await FinishAsync(id, result, "Confirm", "Service request confirmed");
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Services.Assign)]
    public async Task<IActionResult> Assign(int id, string? providerUserId)
    {
        var result = await _requests.AssignAsync(id, providerUserId ?? "", User.UserId() ?? "");
        return await FinishAsync(id, result, "Assign", "Service request assigned");
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Services.Requests)]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var result = await _requests.RejectAsync(id, User.UserId() ?? "", reason);
        return await FinishAsync(id, result, "Reject", "Service request rejected");
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Services.Requests)]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var result = await _requests.CancelAsync(id, User.UserId() ?? "", isAdmin: true, reason);
        return await FinishAsync(id, result, "Cancel", "Service request cancelled");
    }

    private async Task<IActionResult> FinishAsync(int id, ServiceRequestResult result, string action, string summary)
    {
        if (result.Success)
        {
            await _audit.LogAsync(action, "ServiceRequest", id.ToString(), summary);
            TempData["Success"] = _l["services.admin.updated"];
        }
        else
        {
            TempData["Error"] = result.Error ?? _l["shared.error.generic"];
        }
        return RedirectToAction(nameof(Details), new { id });
    }
}
