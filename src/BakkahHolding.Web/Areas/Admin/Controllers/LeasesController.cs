using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Models.Rent;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
public class LeasesController : Controller
{
    private readonly ILeaseService _leases;
    private readonly IRentInvoiceService _invoices;
    private readonly IRentSupportService _support;
    private readonly ILocalizer _l;

    public LeasesController(ILeaseService leases, IRentInvoiceService invoices, IRentSupportService support, ILocalizer l)
    {
        _leases = leases;
        _invoices = invoices;
        _support = support;
        _l = l;
    }

    private string AdminId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HasPermission(Permissions.Leases.View)]
    public async Task<IActionResult> Index(LeaseStatus? status, int? propertyId, int page = 1)
    {
        var result = await _leases.SearchAsync(new LeaseSearch(status, propertyId, null, Math.Max(1, page), 20));
        var tenants = await _support.GetPartiesAsync(result.Items.Select(l => l.TenantUserId));
        return View(new LeaseListViewModel { Leases = result, Tenants = tenants, Status = status, PropertyId = propertyId });
    }

    [HasPermission(Permissions.Leases.View)]
    public async Task<IActionResult> Details(int id)
    {
        var lease = await _leases.GetAsync(id);
        if (lease == null) return NotFound();
        var tenants = await _support.GetPartiesAsync(new[] { lease.TenantUserId });
        return View(new LeaseDetailsViewModel
        {
            Lease = lease,
            Tenant = tenants.GetValueOrDefault(lease.TenantUserId),
            Invoices = await _invoices.ListForLeaseAsync(id)
        });
    }

    [HttpGet]
    [HasPermission(Permissions.Leases.Manage)]
    public async Task<IActionResult> Create(int? propertyId)
    {
        var model = new LeaseFormModel { Properties = await _support.ListRentablePropertiesAsync(propertyId) };
        if (propertyId.HasValue)
        {
            model.PropertyId = propertyId.Value;
            var props = await _support.GetPropertiesAsync(new[] { propertyId.Value });
            if (props.TryGetValue(propertyId.Value, out var p) && p.RentAmount is > 0) model.MonthlyRent = p.RentAmount.Value;
        }
        return View("Form", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leases.Manage)]
    public async Task<IActionResult> Create(LeaseFormModel model)
    {
        var request = await BuildRequestAsync(model);
        if (request == null) return await ReturnFormAsync(model, _l["rent.error.tenantNotFound"]);
        var result = await _leases.CreateAsync(request);
        if (!result.Success) return await ReturnFormAsync(model, result.Error);
        TempData["Success"] = _l["rent.lease.created"];
        return RedirectToAction(nameof(Details), new { id = result.Lease!.Id });
    }

    [HttpGet]
    [HasPermission(Permissions.Leases.Manage)]
    public async Task<IActionResult> Edit(int id)
    {
        var lease = await _leases.GetAsync(id);
        if (lease == null) return NotFound();
        if (lease.Status != LeaseStatus.Draft)
        {
            TempData["Error"] = _l["rent.error.leaseNotDraft"];
            return RedirectToAction(nameof(Details), new { id });
        }
        var tenants = await _support.GetPartiesAsync(new[] { lease.TenantUserId });
        var model = new LeaseFormModel
        {
            Id = lease.Id,
            PropertyId = lease.PropertyId,
            TenantEmail = tenants.GetValueOrDefault(lease.TenantUserId)?.Email,
            StartDate = lease.StartDate,
            EndDate = lease.EndDate,
            MonthlyRent = lease.MonthlyRent,
            SecurityDeposit = lease.SecurityDeposit,
            DueDay = lease.DueDay,
            GraceDaysOverride = lease.GraceDaysOverride,
            LateFeeFixedOverride = lease.LateFeeFixedOverride,
            LateFeePercentOverride = lease.LateFeePercentOverride,
            Notes = lease.Notes,
            Properties = await _support.ListRentablePropertiesAsync(lease.PropertyId)
        };
        return View("Form", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leases.Manage)]
    public async Task<IActionResult> Edit(int id, LeaseFormModel model)
    {
        model.Id = id;
        var request = await BuildRequestAsync(model);
        if (request == null) return await ReturnFormAsync(model, _l["rent.error.tenantNotFound"]);
        var result = await _leases.UpdateAsync(id, request);
        if (!result.Success) return await ReturnFormAsync(model, result.Error);
        TempData["Success"] = _l["rent.lease.updated"];
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leases.Manage)]
    public async Task<IActionResult> Activate(int id)
    {
        var result = await _leases.ActivateAsync(id, AdminId);
        if (result.Success) TempData["Success"] = _l["rent.lease.activated"];
        else TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leases.Manage)]
    public async Task<IActionResult> End(int id, bool terminate = false)
    {
        var result = await _leases.EndAsync(id, AdminId, terminate);
        if (result.Success) TempData["Success"] = _l[terminate ? "rent.lease.terminated" : "rent.lease.ended"];
        else TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<CreateLeaseRequest?> BuildRequestAsync(LeaseFormModel m)
    {
        var tenant = await _support.FindPartyByEmailAsync(m.TenantEmail ?? "");
        if (tenant == null) return null;
        return new CreateLeaseRequest(m.PropertyId, tenant.UserId, m.StartDate, m.EndDate, m.MonthlyRent, m.SecurityDeposit,
            m.DueDay, m.GraceDaysOverride, m.LateFeeFixedOverride, m.LateFeePercentOverride, m.Notes);
    }

    private async Task<IActionResult> ReturnFormAsync(LeaseFormModel model, string? error)
    {
        model.Properties = await _support.ListRentablePropertiesAsync(model.PropertyId == 0 ? null : model.PropertyId);
        ModelState.AddModelError(string.Empty, error ?? _l["shared.error.generic"]);
        return View("Form", model);
    }
}
