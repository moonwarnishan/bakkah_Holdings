using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Modules;

namespace BakkahHolding.Web.Controllers;

/// <summary>
/// SSLCommerz callbacks. [AllowAnonymous] and CSRF-exempt on purpose: the gateway posts from its own domain (browser
/// redirects for success/fail/cancel, a server call for IPN) with no session or antiforgery token. Nothing in the
/// payload is trusted: every confirmation is re-validated with the gateway's validation API and is idempotent.
/// The result page that the browser lands on is owner-only.
/// </summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken]
[EnableRateLimiting(PaymentsWebModule.CallbackRateLimitPolicy)]
public class PaymentCallbackController : Controller
{
    private static readonly Regex TranIdPattern = new("^[A-Za-z0-9_-]{4,100}$", RegexOptions.Compiled);

    // Never copied into the stored callback payload.
    private static readonly HashSet<string> DroppedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "card_no", "store_passwd", "password", "card_issuer_country_code", "card_holder"
    };

    private readonly IPaymentService _payments;
    private readonly ILogger<PaymentCallbackController> _log;

    public PaymentCallbackController(IPaymentService payments, ILogger<PaymentCallbackController> log)
    {
        _payments = payments;
        _log = log;
    }

    [AcceptVerbs("GET", "POST", Route = "payments/sslcommerz/success")]
    [AcceptVerbs("GET", "POST", Route = "payments/success")]
    public async Task<IActionResult> Success(CancellationToken ct)
    {
        var cb = Read("success");
        if (cb.TranId == null) return Redirect("/");
        await SafeAsync(() => _payments.ConfirmPaymentAsync(cb.TranId, cb, ct));
        return Redirect(ResultUrl(cb.TranId));
    }

    [AcceptVerbs("GET", "POST", Route = "payments/sslcommerz/fail")]
    [AcceptVerbs("GET", "POST", Route = "payments/fail")]
    public async Task<IActionResult> Fail(CancellationToken ct)
    {
        var cb = Read("fail");
        if (cb.TranId == null) return Redirect("/");
        // The browser redirect is only a hint (anyone can request this URL): the status changes only if the
        // gateway's own transaction query agrees; otherwise the payment stays Pending and reconciliation decides.
        await SafeAsync(() => _payments.QueryAsync(cb.TranId, ct));
        return Redirect(ResultUrl(cb.TranId));
    }

    [AcceptVerbs("GET", "POST", Route = "payments/sslcommerz/cancel")]
    [AcceptVerbs("GET", "POST", Route = "payments/cancel")]
    public async Task<IActionResult> Cancel(CancellationToken ct)
    {
        var cb = Read("cancel");
        if (cb.TranId == null) return Redirect("/");
        await SafeAsync(() => _payments.QueryAsync(cb.TranId, ct));
        return Redirect(ResultUrl(cb.TranId));
    }

    [HttpPost("payments/sslcommerz/ipn")]
    [HttpPost("payments/ipn")]
    public async Task<IActionResult> Ipn(CancellationToken ct)
    {
        var cb = Read("ipn");
        if (cb.TranId == null) return Ok("IGNORED");

        ConfirmPaymentResult? result = null;
        var status = (cb.Status ?? string.Empty).ToUpperInvariant();
        try
        {
            if (status is "FAILED" or "CANCELLED" or "EXPIRED")
            {
                // Unauthenticated notice: confirm with the gateway before downgrading anything.
                result = await _payments.QueryAsync(cb.TranId, ct);
            }
            else if (status is "VALID" or "VALIDATED")
            {
                result = await _payments.ConfirmPaymentAsync(cb.TranId, cb, ct);
            }
            else
            {
                return Ok("IGNORED");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogError("IPN handling failed: {Type}", ex.GetType().Name);
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // A still-pending payment after a VALID notice means we could not confirm it yet (gateway unreachable,
        // settlement failed): answer 503 so the gateway retries. Everything else is final.
        if (status is "VALID" or "VALIDATED" && result != null && !result.Success && !result.AlreadyProcessed && result.Status == PaymentStatus.Pending && result.PaymentId > 0)
            return StatusCode(StatusCodes.Status503ServiceUnavailable);

        return Ok("OK");
    }

    // ------------------------------------------------------------------------------------------------

    private async Task SafeAsync(Func<Task<ConfirmPaymentResult>> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The browser still lands on the result page, which shows "pending"; reconciliation finishes the job.
            _log.LogError("Payment callback processing failed: {Type}", ex.GetType().Name);
        }
    }

    private string? Value(string key)
    {
        var v = Request.HasFormContentType && Request.Form.TryGetValue(key, out var f) ? f.ToString()
            : Request.Query.TryGetValue(key, out var q) ? q.ToString() : null;
        return string.IsNullOrWhiteSpace(v) ? null : (v.Length > 500 ? v[..500] : v.Trim());
    }

    private GatewayCallback Read(string source)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Take(IEnumerable<KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues>> pairs)
        {
            foreach (var kv in pairs)
            {
                if (dict.Count >= 80) break;
                if (DroppedKeys.Contains(kv.Key)) continue;
                var v = kv.Value.ToString();
                dict[kv.Key] = v.Length > 1000 ? v[..1000] : v;
            }
        }
        Take(Request.Query);
        if (Request.HasFormContentType) Take(Request.Form);

        var tranId = Value("tran_id");
        if (tranId != null && !TranIdPattern.IsMatch(tranId)) tranId = null;

        return new GatewayCallback(
            source, tranId, Value("val_id"), Value("status"), Value("amount"),
            Value("currency_type") ?? Value("currency"), Value("bank_tran_id"),
            JsonSerializer.Serialize(dict));
    }

    private static string ResultUrl(string tranId) => "/payments/result/" + Uri.EscapeDataString(tranId);
}
