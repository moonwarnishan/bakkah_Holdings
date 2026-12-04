using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Models.Rent;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>Tenant view of their own leases. Every read is ownership-checked (no IDOR).</summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.Leases)]
public class LeasesController : Controller
{
    private readonly ILeaseService _leases;
    private readonly IRentInvoiceService _invoices;

    public LeasesController(ILeaseService leases, IRentInvoiceService invoices)
    {
        _leases = leases;
        _invoices = invoices;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    public async Task<IActionResult> Index() => View(await _leases.ListForTenantAsync(UserId));

    public async Task<IActionResult> Details(int id)
    {
        var lease = await _leases.GetForTenantAsync(id, UserId);
        if (lease == null) return NotFound();
        return View(new LeaseDetailsViewModel { Lease = lease, Invoices = await _invoices.ListForLeaseAsync(id) });
    }
}
