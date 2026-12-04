using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Models.Rent;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Rent.Invoices)]
public class RentInvoicesController : Controller
{
    private readonly IRentInvoiceService _invoices;
    private readonly IRentSupportService _support;
    private readonly ILocalizer _l;

    public RentInvoicesController(IRentInvoiceService invoices, IRentSupportService support, ILocalizer l)
    {
        _invoices = invoices;
        _support = support;
        _l = l;
    }

    public Task<IActionResult> Index(RentInvoiceStatus? status, int? leaseId, int? propertyId, string? q,
        DateTime? dueFrom, DateTime? dueTo, bool overdue = false, int page = 1) =>
        ListAsync(new RentInvoiceFilter(status, leaseId, propertyId, null, overdue, dueFrom, dueTo, q, Math.Max(1, page), 20), overdue);

    /// <summary>Overdue view: everything past due (or past grace) and not fully paid, oldest first.</summary>
    public Task<IActionResult> Overdue(int? leaseId, int? propertyId, string? q, int page = 1) =>
        ListAsync(new RentInvoiceFilter(null, leaseId, propertyId, null, true, null, null, q, Math.Max(1, page), 20), true);

    private async Task<IActionResult> ListAsync(RentInvoiceFilter filter, bool overdueView)
    {
        var result = await _support.SearchInvoicesAsync(filter);
        var totals = await _support.TotalsAsync(filter);
        var tenants = await _support.GetPartiesAsync(result.Items.Where(i => i.Lease != null).Select(i => i.Lease!.TenantUserId));
        return View("Index", new InvoiceListViewModel
        {
            Invoices = result, Tenants = tenants, Filter = filter, Totals = totals, OverdueView = overdueView
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var model = await BuildAsync(id);
        return model == null ? NotFound() : View(model);
    }

    /// <summary>Printable statement / receipt.</summary>
    public async Task<IActionResult> Statement(int id)
    {
        var model = await BuildAsync(id);
        return model == null ? NotFound() : View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Void(int id)
    {
        try
        {
            await _invoices.VoidAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "");
            TempData["Success"] = _l["rent.invoice.voided"];
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Runs the monthly job immediately (useful after activating a lease). Idempotent.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RunNow()
    {
        var now = DateTime.UtcNow;
        var created = await _invoices.GenerateDueInvoicesAsync(now);
        await _invoices.ApplyLateFeesAsync(now);
        TempData["Success"] = _l.Get("rent.invoice.generated", created);
        return RedirectToAction(nameof(Index));
    }

    private async Task<InvoiceDetailsViewModel?> BuildAsync(int id)
    {
        var invoice = await _invoices.GetAsync(id);
        if (invoice == null) return null;
        var tenants = invoice.Lease == null
            ? new Dictionary<string, RentParty>()
            : await _support.GetPartiesAsync(new[] { invoice.Lease.TenantUserId });
        return new InvoiceDetailsViewModel
        {
            Invoice = invoice,
            Tenant = invoice.Lease == null ? null : tenants.GetValueOrDefault(invoice.Lease.TenantUserId),
            Payments = await _support.PaidPaymentsForInvoiceAsync(id),
            IsAdmin = true
        };
    }
}
