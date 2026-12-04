using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Payments;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Admin payments list and detail (with ledger), gateway query, risk review decisions and refund records.</summary>
[Area(AppConstants.Areas.Admin)]
public class PaymentsController : Controller
{
    private readonly IPaymentService _payments;
    private readonly IPaymentAdminService _admin;
    private readonly IPaymentLedgerService _ledger;
    private readonly IReportingService _reporting;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public PaymentsController(
        IPaymentService payments, IPaymentAdminService admin, IPaymentLedgerService ledger,
        IReportingService reporting, IAuditLogService audit, ILocalizer localizer)
    {
        _payments = payments;
        _admin = admin;
        _ledger = ledger;
        _reporting = reporting;
        _audit = audit;
        _l = localizer;
    }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    [HasPermission(Permissions.Payments.View)]
    public async Task<IActionResult> Index(
        PaymentStatus? status, PaymentPurposeType? purpose, PaymentMethod? method, string? q,
        DateTime? from, DateTime? to, int page = 1, CancellationToken ct = default)
    {
        var search = new PaymentSearch(status, purpose, method, q, from, to, null, page, 20);
        var result = await _payments.SearchAsync(search, ct);
        var summary = await _reporting.GetPaymentSummaryAsync(from, to, ct);
        return View(new PaymentsIndexViewModel
        {
            Result = result, Summary = summary, Status = status, Purpose = purpose, Method = method,
            Query = q, From = from, To = to
        });
    }

    [HttpGet]
    [HasPermission(Permissions.Payments.View)]
    public async Task<IActionResult> Details(int id, CancellationToken ct = default)
    {
        var model = await BuildDetailsAsync(id, ct);
        return model == null ? NotFound() : View(model);
    }

    /// <summary>Asks the gateway about the transaction and reconciles it (confirm / fail / expire).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Payments.Manage)]
    public async Task<IActionResult> Query(int id, CancellationToken ct = default)
    {
        var payment = await _payments.GetAsync(id, ct);
        if (payment == null) return NotFound();

        var result = await _payments.QueryAsync(payment.TranId, ct);
        await _audit.LogAsync("PaymentQuery", "Payment", id.ToString(CultureInfo.InvariantCulture),
            $"Queried gateway for payment {payment.TranId}: {result.Status}");
        TempData["PaymentsSuccess"] = _l.Get("payments.admin.queried", _l["payments.status." + result.Status.ToString().ToLowerInvariant()]);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Payments.Manage)]
    public async Task<IActionResult> Approve(int id, ReviewNoteForm form, CancellationToken ct = default)
    {
        try
        {
            var result = await _admin.ApproveReviewAsync(id, ActorId, form.Note, ct);
            await _audit.LogAsync("PaymentApproved", "Payment", id.ToString(CultureInfo.InvariantCulture), "Payment approved after review");
            if (result.Success) TempData["PaymentsSuccess"] = _l["payments.admin.approved"];
            else TempData["PaymentsError"] = result.Message ?? _l["payments.error.settlementFailed"];
        }
        catch (PaymentValidationException ex)
        {
            TempData["PaymentsError"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Payments.Manage)]
    public async Task<IActionResult> RejectReview(int id, ReviewNoteForm form, CancellationToken ct = default)
    {
        try
        {
            await _admin.RejectReviewAsync(id, ActorId, form.Note, ct);
            await _audit.LogAsync("PaymentRejected", "Payment", id.ToString(CultureInfo.InvariantCulture), "Payment rejected after review");
            TempData["PaymentsSuccess"] = _l["payments.admin.rejected"];
        }
        catch (PaymentValidationException ex)
        {
            TempData["PaymentsError"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Plain admin-recorded refund (no policy). Uses the gateway refund API when the payment has a bank transaction id.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Payments.Refund)]
    public async Task<IActionResult> Refund(int id, RefundForm form, CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["PaymentsError"] = _l["shared.error.validation"];
            return RedirectToAction(nameof(Details), new { id });
        }
        try
        {
            var refund = await _payments.RecordRefundAsync(id, form.Amount, form.Reason, ActorId, ct);
            await _audit.LogAsync("PaymentRefund", "Payment", id.ToString(CultureInfo.InvariantCulture),
                $"Refund of {refund.Amount.ToString("0.00", CultureInfo.InvariantCulture)} {refund.Currency} recorded ({refund.Status})",
                new { refundId = refund.Id, status = refund.Status.ToString() });
            TempData[refund.Status == RefundStatus.Failed ? "PaymentsError" : "PaymentsSuccess"] =
                _l["payments.admin.refund." + refund.Status.ToString().ToLowerInvariant()];
        }
        catch (PaymentValidationException ex)
        {
            TempData["PaymentsError"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    [HasPermission(Permissions.Payments.View)]
    public async Task<IActionResult> Export(
        PaymentStatus? status, PaymentPurposeType? purpose, PaymentMethod? method, string? q,
        DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,TranId,Purpose,Method,Status,Amount,Currency,Customer,Created,Paid");
        for (var page = 1; page <= 50; page++) // hard cap: 50 pages x 100 rows
        {
            var result = await _payments.SearchAsync(new PaymentSearch(status, purpose, method, q, from, to, null, page, 100), ct);
            foreach (var p in result.Items)
            {
                sb.AppendLine(string.Join(',',
                    p.Id.ToString(CultureInfo.InvariantCulture), Csv(p.TranId), p.Purpose, p.Method, p.Status,
                    p.Amount.ToString("0.00", CultureInfo.InvariantCulture), p.Currency, Csv(p.CustomerName),
                    p.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    p.PaidAt?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? ""));
            }
            if (page >= result.TotalPages) break;
        }
        await _audit.LogAsync("PaymentExport", "Payment", null, "Payments exported to CSV");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", "payments.csv");
    }

    private async Task<PaymentDetailsViewModel?> BuildDetailsAsync(int id, CancellationToken ct)
    {
        var payment = await _payments.GetAsync(id, ct);
        if (payment == null) return null;
        var refunds = await _admin.RefundsForPaymentAsync(id, ct);
        var refunded = refunds.Where(r => r.Status != RefundStatus.Failed).Sum(r => r.Amount);
        return new PaymentDetailsViewModel
        {
            Payment = payment,
            Ledger = await _ledger.ForPaymentAsync(id, ct),
            Refunds = refunds,
            BankTransfer = await _admin.BankTransferForPaymentAsync(id, ct),
            RefundableAmount = payment.Status is PaymentStatus.Paid or PaymentStatus.Review ? Math.Max(0m, payment.Amount - refunded) : 0m
        };
    }

    /// <summary>CSV cell with quoting and spreadsheet formula injection protection.</summary>
    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var v = value;
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }
}
