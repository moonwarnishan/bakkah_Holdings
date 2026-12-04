using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Models.Rent;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>Tenant rent invoices with Pay-now. Every read is ownership-checked (no IDOR).</summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.RentInvoices)]
public class RentInvoicesController : Controller
{
    private readonly IRentInvoiceService _invoices;
    private readonly IRentSupportService _support;
    private readonly ISiteSettings _settings;
    private readonly ILocalizer _l;

    public RentInvoicesController(IRentInvoiceService invoices, IRentSupportService support, ISiteSettings settings, ILocalizer l)
    {
        _invoices = invoices;
        _support = support;
        _settings = settings;
        _l = l;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    public async Task<IActionResult> Index()
    {
        var list = await _invoices.ListForTenantAsync(UserId);
        var totals = new RentInvoiceTotals(
            list.Count(i => i.Status != RentInvoiceStatus.Void),
            list.Where(i => i.Status != RentInvoiceStatus.Void).Sum(i => i.Amount + i.LateFee),
            list.Where(i => i.Status != RentInvoiceStatus.Void).Sum(i => i.PaidAmount),
            list.Where(i => i.Status != RentInvoiceStatus.Void).Sum(i => i.OutstandingAmount));
        return View(new InvoiceListViewModel
        {
            Invoices = new PagedList<RentInvoice>(list, 1, Math.Max(1, list.Count), list.Count),
            Totals = totals
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var model = await BuildAsync(id);
        return model == null ? NotFound() : View(model);
    }

    /// <summary>Printable statement / receipt of the tenant's own invoice.</summary>
    public async Task<IActionResult> Statement(int id)
    {
        var model = await BuildAsync(id);
        return model == null ? NotFound() : View(model);
    }

    /// <summary>Pay now: a new gateway session for the outstanding balance (or a partial amount). No auto-debit.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int id, decimal? amount)
    {
        var invoice = await _invoices.GetForTenantAsync(id, UserId);
        if (invoice == null) return NotFound();

        var result = await _support.PayInvoiceAsync(id, UserId, amount);
        if (result.Success && !string.IsNullOrWhiteSpace(result.RedirectUrl))
            return Redirect(result.RedirectUrl);

        var payAmount = amount ?? invoice.OutstandingAmount;
        if (result.ExceedsGatewayCap && (await _settings.GetAsync()).Payment.Bank.Enabled)
        {
            // Over the gateway cap (or gateway off): continue with a manual bank transfer confirmed by an admin.
            TempData["Error"] = result.Error;
            return Redirect($"/User/Payments/BankTransfer?purpose=Rent&refId={id}&amount=" +
                            payAmount.ToString("0.00", CultureInfo.InvariantCulture));
        }

        TempData["Error"] = result.Error ?? _l["rent.error.paymentStart"];
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<InvoiceDetailsViewModel?> BuildAsync(int id)
    {
        var invoice = await _invoices.GetForTenantAsync(id, UserId);
        if (invoice == null) return null;
        var p = (await _settings.GetAsync()).Payment;
        return new InvoiceDetailsViewModel
        {
            Invoice = invoice,
            Payments = await _support.PaidPaymentsForInvoiceAsync(id),
            BankTransferEnabled = p.Bank.Enabled,
            GatewayAvailable = p.GatewayConfigured
        };
    }
}
