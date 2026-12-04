using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Payments;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Read-only view of the append-only payment ledger.</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Payments.View)]
public class PaymentLedgerController : Controller
{
    private readonly IPaymentLedgerService _ledger;

    public PaymentLedgerController(IPaymentLedgerService ledger) => _ledger = ledger;

    [HttpGet]
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, LedgerEntryType? type, int page = 1, CancellationToken ct = default)
    {
        var result = await _ledger.SearchAsync(from, to, type, page, 50, ct);
        return View(new LedgerIndexViewModel { Result = result, From = from, To = to, Type = type });
    }
}
