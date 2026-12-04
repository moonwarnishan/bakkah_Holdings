using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Payments;
using BakkahHolding.Web.ViewModels.Payments;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Manual bank transfers: list, inspect proof, confirm (marks the payment Paid) or reject.</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Payments.BankTransfers)]
public class BankTransfersController : Controller
{
    private readonly IBankTransferService _transfers;
    private readonly ReceiptStorage _receipts;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public BankTransfersController(IBankTransferService transfers, ReceiptStorage receipts, IAuditLogService audit, ILocalizer localizer)
    {
        _transfers = transfers;
        _receipts = receipts;
        _audit = audit;
        _l = localizer;
    }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<IActionResult> Index(BankTransferStatus? status, int page = 1, CancellationToken ct = default)
    {
        var result = await _transfers.ListAsync(status, page, 20, ct);
        return View(new BankTransfersIndexViewModel { Result = result, Status = status });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken ct = default)
    {
        var record = await _transfers.GetAsync(id, ct);
        return record == null ? NotFound() : View(record);
    }

    /// <summary>Streams the proof file (stored outside wwwroot). Permission protected, never publicly linkable.</summary>
    [HttpGet]
    public async Task<IActionResult> Receipt(int id, CancellationToken ct = default)
    {
        var record = await _transfers.GetAsync(id, ct);
        var file = _receipts.Open(record?.ReceiptFile);
        if (file == null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return File(file.Stream, file.ContentType);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int id, ReviewNoteForm form, CancellationToken ct = default)
    {
        try
        {
            var result = await _transfers.ConfirmAsync(id, ActorId, form.Note, ct);
            await _audit.LogAsync("BankTransferConfirmed", "BankTransferRecord", id.ToString(CultureInfo.InvariantCulture),
                "Bank transfer confirmed", new { paymentId = result.PaymentId, status = result.Status.ToString() });
            if (result.Success) TempData["PaymentsSuccess"] = _l["payments.bank.admin.confirmed"];
            else TempData["PaymentsError"] = result.Message ?? _l["payments.error.settlementFailed"];
        }
        catch (PaymentValidationException ex)
        {
            TempData["PaymentsError"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, ReviewNoteForm form, CancellationToken ct = default)
    {
        try
        {
            await _transfers.RejectAsync(id, ActorId, form.Note, ct);
            await _audit.LogAsync("BankTransferRejected", "BankTransferRecord", id.ToString(CultureInfo.InvariantCulture), "Bank transfer rejected");
            TempData["PaymentsSuccess"] = _l["payments.bank.admin.rejected"];
        }
        catch (PaymentValidationException ex)
        {
            TempData["PaymentsError"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }
}
