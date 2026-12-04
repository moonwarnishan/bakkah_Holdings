using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Payments;
using BakkahHolding.Web.ViewModels.Payments;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>
/// Customer payment history and manual bank transfer submission (used for amounts above the gateway cap or by
/// choice). Every read is scoped to the signed-in user (no IDOR); the amount a customer may claim is limited by
/// what the server says is outstanding.
/// </summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.Payments)]
public class PaymentsController : Controller
{
    private readonly IPaymentService _payments;
    private readonly IBankTransferService _transfers;
    private readonly IPaymentPurposeResolver _resolver;
    private readonly ReceiptStorage _receipts;
    private readonly ISiteSettings _settings;
    private readonly ILocalizer _l;

    public PaymentsController(
        IPaymentService payments, IBankTransferService transfers, IPaymentPurposeResolver resolver,
        ReceiptStorage receipts, ISiteSettings settings, ILocalizer localizer)
    {
        _payments = payments;
        _transfers = transfers;
        _resolver = resolver;
        _receipts = receipts;
        _settings = settings;
        _l = localizer;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
    {
        var payments = await _payments.SearchAsync(new PaymentSearch(UserId: UserId, Page: page, PageSize: 15), ct);
        var transfers = await _transfers.ListForUserAsync(UserId, ct);
        return View(new UserPaymentsViewModel { Payments = payments, Transfers = transfers });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken ct = default)
    {
        var payment = await _payments.GetForUserAsync(id, UserId, ct);
        if (payment == null) return NotFound();
        var transfers = await _transfers.ListForUserAsync(UserId, ct);
        return View(new UserPaymentDetailsViewModel
        {
            Payment = payment,
            BankTransfer = transfers.FirstOrDefault(t => t.PaymentId == payment.Id)
        });
    }

    [HttpGet]
    public async Task<IActionResult> BankTransfer(PaymentPurposeType purpose, int refId, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(purpose)) return NotFound();
        var info = await _resolver.ResolveForUserAsync(purpose, refId, UserId, ct);
        if (!info.Found) return NotFound();

        return View(new BankTransferForm
        {
            Purpose = purpose,
            RefId = refId,
            Amount = info.Outstanding,
            TargetReference = info.Reference,
            Outstanding = info.Outstanding,
            Currency = info.Currency
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> BankTransfer(BankTransferForm form, IFormFile? receipt, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(form.Purpose)) return NotFound();
        var info = await _resolver.ResolveForUserAsync(form.Purpose, form.RefId, UserId, ct);
        if (!info.Found) return NotFound();

        // Display-only fields always come from the server, never from the post.
        form.TargetReference = info.Reference;
        form.Outstanding = info.Outstanding;
        form.Currency = info.Currency;

        if (!ModelState.IsValid) return View(form);

        var saved = await _receipts.SaveAsync(receipt, ct);
        if (!saved.Success)
        {
            ModelState.AddModelError("receipt", _l[saved.ErrorKey ?? "payments.error.receiptInvalid"]);
            return View(form);
        }

        try
        {
            var record = await _transfers.SubmitAsync(new SubmitBankTransferRequest(
                form.Purpose, form.RefId, form.Amount, info.Currency, UserId,
                form.BankName, form.SenderName, form.ReferenceNo ?? string.Empty, form.TransferDate, saved.StoredName, form.Notes), ct);
            TempData["PaymentsSuccess"] = _l["payments.bank.submitted"];
            return RedirectToAction(nameof(Details), new { id = record.PaymentId });
        }
        catch (PaymentValidationException ex)
        {
            _receipts.Delete(saved.StoredName);
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(form);
        }
    }

    /// <summary>The customer's own proof file (owner only).</summary>
    [HttpGet]
    public async Task<IActionResult> Receipt(int id, CancellationToken ct = default)
    {
        var transfers = await _transfers.ListForUserAsync(UserId, ct);
        var record = transfers.FirstOrDefault(t => t.Id == id);
        var file = _receipts.Open(record?.ReceiptFile);
        if (file == null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return File(file.Stream, file.ContentType);
    }
}
