using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Payments;

internal static class PaymentText
{
    public static string? Trunc(string? value, int max) =>
        value == null ? null : value.Length <= max ? value : value[..max];

    public static string RandomHex(int bytes) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes));

    public static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// M7 payment engine. Creates one Payment per gateway session, confirms it idempotently (always re-validated with
/// the gateway), writes the append-only ledger for every money event and notifies the purpose handlers
/// (M6 / M8 / M9) inside the same database transaction so a failed settlement leaves the payment Pending
/// and the next IPN / reconciliation run retries it.
/// </summary>
public sealed class PaymentService : IPaymentService, IPaymentAdminService
{
    private const int RawJsonMax = 20000;

    private readonly ApplicationDbContext _db;
    private readonly ISiteSettings _settings;
    private readonly ISslCommerzGateway _gateway;
    private readonly IServiceProvider _services;
    private readonly IHttpContextAccessor _http;
    private readonly IConfiguration _config;
    private readonly ILocalizer _l;
    private readonly ILogger<PaymentService> _log;

    public PaymentService(
        ApplicationDbContext db, ISiteSettings settings, ISslCommerzGateway gateway, IServiceProvider services,
        IHttpContextAccessor http, IConfiguration config, ILocalizer localizer, ILogger<PaymentService> log)
    {
        _db = db;
        _settings = settings;
        _gateway = gateway;
        _services = services;
        _http = http;
        _config = config;
        _l = localizer;
        _log = log;
    }

    // ------------------------------------------------------------------------------------------------
    // Session creation
    // ------------------------------------------------------------------------------------------------

    public async Task<PaymentSessionResult> CreateSessionAsync(CreatePaymentRequest request, CancellationToken ct = default)
    {
        var site = await _settings.GetAsync(ct);
        var ps = site.Payment;

        var amount = PaymentText.Money(request.Amount);
        var currency = (request.Currency ?? string.Empty).Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
            return PaymentSessionResult.Fail(_l["payments.error.currency"]);
        if (amount <= 0m)
            return PaymentSessionResult.Fail(_l["payments.error.amount"]);
        if (ps.MaxGatewayAmount > 0m && amount > ps.MaxGatewayAmount)
            return PaymentSessionResult.Fail(_l.Get("payments.error.overCap", ps.MaxGatewayAmount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)), exceedsCap: true);
        if (amount < ps.MinGatewayAmount)
            return PaymentSessionResult.Fail(_l.Get("payments.error.belowMin", ps.MinGatewayAmount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
        if (!ps.GatewayConfigured)
            return PaymentSessionResult.Fail(_l["payments.error.gatewayOff"]);
        if (string.IsNullOrWhiteSpace(request.ProductName))
            return PaymentSessionResult.Fail(_l["payments.error.product"]);

        var now = DateTime.UtcNow;

        // A double click or second tab must not create a second full-amount session for the same thing: reuse the
        // still-open session of the same customer and amount.
        var userKey = string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId;
        var open = await _db.Payments.AsNoTracking()
            .Where(p => p.Method == PaymentMethod.SslCommerz && p.Status == PaymentStatus.Pending
                        && p.PurposeType == request.Purpose && p.PurposeRefId == request.PurposeRefId
                        && p.UserId == userKey && p.Amount == amount && p.Currency == currency
                        && p.GatewayPageUrl != null && p.ExpiresAt != null && p.ExpiresAt > now)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync(ct);
        if (open != null)
            return new PaymentSessionResult(true, open.Id, open.TranId, open.GatewayPageUrl, null);

        var payment = new Payment
        {
            TranId = NewTranId(request.Purpose),
            PurposeType = request.Purpose,
            PurposeRefId = request.PurposeRefId,
            UserId = string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId,
            Amount = amount,
            Currency = currency,
            Status = PaymentStatus.Pending,
            Method = PaymentMethod.SslCommerz,
            Description = PaymentText.Trunc(request.ProductName.Trim(), 500),
            CustomerName = PaymentText.Trunc(request.CustomerName?.Trim(), 200),
            CustomerEmail = PaymentText.Trunc(request.CustomerEmail?.Trim(), 200),
            CustomerPhone = PaymentText.Trunc(request.CustomerPhone?.Trim(), 30),
            ExpiresAt = now.AddMinutes(Math.Clamp(ps.PaymentExpiryMinutes <= 0 ? 30 : ps.PaymentExpiryMinutes, 5, 1440))
        };
        _db.Payments.Add(payment);
        await _db.SaveChangesAsync(ct);
        AddLedger(payment, LedgerEntryType.Initiated, LedgerDirection.None, amount, "Gateway session requested");
        await _db.SaveChangesAsync(ct);

        var baseUrl = await BaseUrlAsync(site.Branding.WebsiteUrl);
        var init = new GatewayInitRequest(
            payment.TranId, amount, currency,
            baseUrl + "/payments/sslcommerz/success", baseUrl + "/payments/sslcommerz/fail",
            baseUrl + "/payments/sslcommerz/cancel", baseUrl + "/payments/sslcommerz/ipn",
            payment.Description ?? "Payment", string.IsNullOrWhiteSpace(request.ProductCategory) ? "General" : request.ProductCategory,
            string.IsNullOrWhiteSpace(request.CustomerName) ? "Customer" : request.CustomerName.Trim(),
            GatewayEmail(request.CustomerEmail, site.Contact.Email),
            string.IsNullOrWhiteSpace(request.CustomerPhone) ? site.Contact.Phone : request.CustomerPhone.Trim(),
            string.IsNullOrWhiteSpace(request.CustomerAddress) ? DefaultText(site.Contact.Address.En, "N/A") : request.CustomerAddress.Trim(),
            string.IsNullOrWhiteSpace(request.CustomerCity) ? DefaultText(site.Contact.City, "N/A") : request.CustomerCity.Trim(),
            string.IsNullOrWhiteSpace(request.CustomerPostcode) ? DefaultText(site.Contact.Postcode, "0000") : request.CustomerPostcode.Trim(),
            payment.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            request.UseGatewayEmi && ps.GatewayEmiEnabled, request.EmiInstallments);

        GatewayInitResult result;
        try
        {
            result = await _gateway.InitSessionAsync(init, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError("Gateway init failed for payment {PaymentId}: {Type}", payment.Id, ex.GetType().Name);
            result = new GatewayInitResult(false, null, null, "gateway error", null);
        }

        if (!result.Success || !IsTrustedGatewayUrl(result.GatewayPageUrl))
        {
            payment.Status = PaymentStatus.Failed;
            payment.FailureReason = PaymentText.Trunc(result.Error ?? "Gateway did not return a checkout page", 500);
            payment.RawInitResponseJson = PaymentText.Trunc(result.RawJson, RawJsonMax);
            AddLedger(payment, LedgerEntryType.Failed, LedgerDirection.None, amount, "Gateway session could not be created");
            await _db.SaveChangesAsync(ct);
            return PaymentSessionResult.Fail(_l["payments.error.sessionFailed"]);
        }

        payment.SessionKey = PaymentText.Trunc(result.SessionKey, 200);
        payment.GatewayPageUrl = PaymentText.Trunc(result.GatewayPageUrl, 1000);
        payment.RawInitResponseJson = PaymentText.Trunc(result.RawJson, RawJsonMax);
        await _db.SaveChangesAsync(ct);

        return new PaymentSessionResult(true, payment.Id, payment.TranId, payment.GatewayPageUrl, null);
    }

    // ------------------------------------------------------------------------------------------------
    // Confirmation (success redirect, IPN, reconciliation, admin query)
    // ------------------------------------------------------------------------------------------------

    public async Task<ConfirmPaymentResult> ConfirmPaymentAsync(string tranId, GatewayCallback? callback = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tranId))
            return new ConfirmPaymentResult(false, PaymentStatus.Failed, 0, false, _l["payments.error.unknownTransaction"]);

        var payment = await _db.Payments.FirstOrDefaultAsync(p => p.TranId == tranId, ct);
        if (payment == null)
            return new ConfirmPaymentResult(false, PaymentStatus.Failed, 0, false, _l["payments.error.unknownTransaction"]);
        if (payment.Method != PaymentMethod.SslCommerz)
            return Result(payment, false, _l["payments.error.notGateway"]);
        if (payment.Status is PaymentStatus.Paid or PaymentStatus.Refunded)
            return Already(payment);
        if (payment.Status == PaymentStatus.Review)
            return Result(payment, false, _l["payments.result.review"]);
        // An admin rejected this payment after review: that decision is final and must not be undone by a later callback
        // or by reconciliation re-validating the same (still VALID) transaction.
        if (payment.Status == PaymentStatus.Failed && await IsAdminRejectedAsync(payment.Id, ct))
            return Already(payment);

        // Record that the gateway called us (never trusted, only logged).
        payment.CallbackCount++;
        payment.LastCheckedAt = DateTime.UtcNow;
        if (callback != null && string.Equals(callback.Source, "ipn", StringComparison.OrdinalIgnoreCase))
            payment.RawIpnJson = PaymentText.Trunc(callback.RawJson, RawJsonMax);
        AddLedger(payment, LedgerEntryType.GatewayCallback, LedgerDirection.None, payment.Amount,
            "Callback from " + (callback?.Source ?? "system"));
        await SaveWithConcurrencyAsync(ct);

        var valId = string.IsNullOrWhiteSpace(callback?.ValId) ? payment.ValId : callback!.ValId;
        if (string.IsNullOrWhiteSpace(valId))
        {
            var q = await _gateway.QueryByTranIdAsync(tranId, ct);
            if (!q.Reachable) return Result(payment, false, _l["payments.error.gatewayUnreachable"]);
            if (q.IsValidStatus && !string.IsNullOrWhiteSpace(q.ValId)) valId = q.ValId;
            else if (q.Found && q.IsFailedStatus)
                return await MarkNotCompletedAsync(tranId, MapFailedStatus(q.Status), "Gateway status " + q.Status, callback, ct);
            else return Result(payment, false, _l["payments.result.pending"]);
        }

        var v = await _gateway.ValidateAsync(valId!, ct);
        if (!v.Reachable) return Result(payment, false, _l["payments.error.gatewayUnreachable"]);

        payment.RawValidationJson = PaymentText.Trunc(v.RawJson, RawJsonMax);
        payment.GatewayStatus = PaymentText.Trunc(v.Status, 30);
        payment.LastCheckedAt = DateTime.UtcNow;

        if (!v.IsValidStatus)
        {
            AddLedger(payment, LedgerEntryType.Validated, LedgerDirection.None, payment.Amount,
                "Validation did not confirm the payment (status " + PaymentText.Trunc(v.Status, 30) + ")");
            await SaveWithConcurrencyAsync(ct);
            return Result(payment, false, _l["payments.result.pending"]);
        }

        // The validated record must describe THIS transaction. A val_id that belongs to another transaction
        // (for example replayed against someone else's tran_id) is ignored and changes nothing.
        if (!string.Equals(v.TranId, payment.TranId, StringComparison.Ordinal))
        {
            AddLedger(payment, LedgerEntryType.Validated, LedgerDirection.None, payment.Amount, "Validation belongs to a different transaction; ignored");
            await SaveWithConcurrencyAsync(ct);
            _log.LogWarning("Payment {PaymentId}: validation tran_id mismatch ignored", payment.Id);
            return Result(payment, false, _l["payments.result.pending"]);
        }

        // Amount and currency must match what we asked for; otherwise money may have moved wrongly => human review.
        string? mismatch = null;
        if (!string.Equals(v.Currency, payment.Currency, StringComparison.OrdinalIgnoreCase)) mismatch = "currency mismatch";
        else if (v.Amount == null || v.Amount.Value != payment.Amount) mismatch = "amount mismatch";

        ApplyGatewayFields(payment, v, valId!);

        if (mismatch != null)
        {
            payment.Status = PaymentStatus.Review;
            payment.FailureReason = PaymentText.Trunc("Validation " + mismatch, 500);
            AddLedger(payment, LedgerEntryType.ReviewFlagged, LedgerDirection.None, payment.Amount, payment.FailureReason);
            await SaveWithConcurrencyAsync(ct);
            _log.LogWarning("Payment {PaymentId} flagged for review: {Reason}", payment.Id, mismatch);
            return Result(payment, false, _l["payments.result.review"]);
        }

        if (v.RiskLevel == 1)
        {
            payment.Status = PaymentStatus.Review;
            payment.FailureReason = PaymentText.Trunc("Gateway risk level 1" + (string.IsNullOrWhiteSpace(v.RiskTitle) ? "" : ": " + v.RiskTitle), 500);
            AddLedger(payment, LedgerEntryType.ReviewFlagged, LedgerDirection.None, payment.Amount, payment.FailureReason);
            await SaveWithConcurrencyAsync(ct);
            return Result(payment, false, _l["payments.result.review"]);
        }

        // Persist the validation data now; SettleAsync re-checks state inside the transaction.
        await SaveWithConcurrencyAsync(ct);

        return await SettleAsync(payment.Id, new SettleOptions
        {
            Manual = false,
            Apply = p => ApplyGatewayFields(p, v, valId!),
            ValId = valId,
            BankTranId = v.BankTranId,
            Note = "Validated with gateway (" + (callback?.Source ?? "system") + ")"
        }, ct);
    }

    public async Task<ConfirmPaymentResult> MarkNotCompletedAsync(
        string tranId, PaymentStatus status, string? reason, GatewayCallback? callback = null, CancellationToken ct = default)
    {
        var payment = await _db.Payments.FirstOrDefaultAsync(p => p.TranId == tranId, ct);
        if (payment == null)
            return new ConfirmPaymentResult(false, PaymentStatus.Failed, 0, false, _l["payments.error.unknownTransaction"]);
        if (payment.Method != PaymentMethod.SslCommerz)
            return Result(payment, false, _l["payments.error.notGateway"]);

        // Never downgrade money that was captured or is under review.
        if (payment.Status is PaymentStatus.Paid or PaymentStatus.Refunded or PaymentStatus.Review)
            return Already(payment);

        if (status is not (PaymentStatus.Failed or PaymentStatus.Cancelled or PaymentStatus.Expired))
            status = PaymentStatus.Failed;
        if (payment.Status == status) return Already(payment);

        payment.Status = status;
        payment.FailureReason = PaymentText.Trunc(reason, 500);
        payment.CallbackCount++;
        payment.LastCheckedAt = DateTime.UtcNow;
        if (callback != null && string.Equals(callback.Source, "ipn", StringComparison.OrdinalIgnoreCase))
            payment.RawIpnJson = PaymentText.Trunc(callback.RawJson, RawJsonMax);
        AddLedger(payment,
            status switch { PaymentStatus.Cancelled => LedgerEntryType.Cancelled, PaymentStatus.Expired => LedgerEntryType.Expired, _ => LedgerEntryType.Failed },
            LedgerDirection.None, payment.Amount, PaymentText.Trunc(reason ?? status.ToString(), 1000));
        await SaveWithConcurrencyAsync(ct);
        return Result(payment, true, null);
    }

    public async Task<ConfirmPaymentResult> QueryAsync(string tranId, CancellationToken ct = default)
    {
        var payment = await _db.Payments.FirstOrDefaultAsync(p => p.TranId == tranId, ct);
        if (payment == null)
            return new ConfirmPaymentResult(false, PaymentStatus.Failed, 0, false, _l["payments.error.unknownTransaction"]);
        if (payment.Method != PaymentMethod.SslCommerz || payment.Status is PaymentStatus.Paid or PaymentStatus.Refunded or PaymentStatus.Review)
            return Already(payment);
        if (payment.Status == PaymentStatus.Failed && await IsAdminRejectedAsync(payment.Id, ct))
            return Already(payment);

        var q = await _gateway.QueryByTranIdAsync(tranId, ct);
        payment.LastCheckedAt = DateTime.UtcNow;
        if (!q.Reachable)
        {
            await SaveWithConcurrencyAsync(ct);
            return Result(payment, false, _l["payments.error.gatewayUnreachable"]);
        }

        AddLedger(payment, LedgerEntryType.ReconcileChecked, LedgerDirection.None, payment.Amount,
            q.Found ? "Gateway status " + PaymentText.Trunc(q.Status, 30) : "Not found at gateway");
        await SaveWithConcurrencyAsync(ct);

        if (q.Found && q.IsValidStatus)
        {
            return await ConfirmPaymentAsync(tranId,
                new GatewayCallback("reconcile", tranId, q.ValId, q.Status, null, null, q.BankTranId, q.RawJson), ct);
        }
        if (q.Found && q.IsFailedStatus)
            return await MarkNotCompletedAsync(tranId, MapFailedStatus(q.Status), "Gateway status " + q.Status, null, ct);

        if (payment.Status == PaymentStatus.Pending && payment.ExpiresAt.HasValue && payment.ExpiresAt.Value < DateTime.UtcNow)
            return await MarkNotCompletedAsync(tranId, PaymentStatus.Expired, "Session expired without payment", null, ct);

        return Result(payment, false, _l["payments.result.pending"]);
    }

    public async Task<int> ReconcilePendingAsync(CancellationToken ct = default)
    {
        var ps = (await _settings.GetAsync(ct)).Payment;
        if (!ps.GatewayConfigured) return 0;

        var now = DateTime.UtcNow;
        var cutoff = now.AddMinutes(-2);
        var recheck = now.AddMinutes(-3);
        var oldest = now.AddDays(-7);

        // Very old sessions are closed only after a final gateway check: money captured late (lost IPN/redirect) or a
        // settlement that kept failing must surface in the review queue instead of silently expiring.
        var stale = await _db.Payments
            .Where(p => p.Status == PaymentStatus.Pending && p.Method == PaymentMethod.SslCommerz && p.CreatedAt < oldest)
            .OrderBy(p => p.CreatedAt).Select(p => p.TranId).Take(50).ToListAsync(ct);

        var changed = 0;
        foreach (var id in stale)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var q = await _gateway.QueryByTranIdAsync(id, ct);
                if (!q.Reachable) continue; // never expire what we could not verify; try again next cycle

                if (q.Found && q.IsValidStatus)
                {
                    var settled = await QueryAsync(id, ct);
                    if (settled.Status == PaymentStatus.Pending)
                    {
                        // Valid at the gateway but settlement keeps failing: hand it to a human.
                        if (await FlagReviewAsync(id, "Valid at gateway but could not be settled automatically after 7 days", ct)) changed++;
                    }
                    else changed++;
                    continue;
                }

                var r = await MarkNotCompletedAsync(id, q.Found && q.IsFailedStatus ? MapFailedStatus(q.Status) : PaymentStatus.Expired,
                    q.Found && q.IsFailedStatus ? "Gateway status " + q.Status : "Session expired without payment", null, ct);
                if (!r.AlreadyProcessed) changed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _db.ChangeTracker.Clear();
                _log.LogError("Reconciliation of a stale payment failed: {Type}", ex.GetType().Name);
            }
        }

        // A Failed/Cancelled/Expired row may have been closed by an untrusted hint or by timing while the customer really
        // paid later. Expired rows are watched longer. Rows an admin rejected after review are never reopened.
        var closedSince = now.AddDays(-3);
        var expiredSince = now.AddDays(-30);
        var closedRecheck = now.AddMinutes(-30);
        var closed = await _db.Payments
            .Where(p => p.Method == PaymentMethod.SslCommerz && p.GatewayPageUrl != null
                        && ((p.Status == PaymentStatus.Expired && p.CreatedAt >= expiredSince)
                            || ((p.Status == PaymentStatus.Failed || p.Status == PaymentStatus.Cancelled) && p.CreatedAt >= closedSince))
                        && (p.LastCheckedAt == null || p.LastCheckedAt < closedRecheck)
                        && !_db.PaymentLedgerEntries.Any(l => l.PaymentId == p.Id && l.EntryType == LedgerEntryType.Failed && l.ActorUserId != null))
            .OrderBy(p => p.LastCheckedAt ?? p.CreatedAt).Select(p => p.TranId).Take(25).ToListAsync(ct);
        foreach (var id in closed)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var r = await QueryAsync(id, ct);
                if (r.Status == PaymentStatus.Paid || r.Status == PaymentStatus.Review) changed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _db.ChangeTracker.Clear();
                _log.LogError("Reconciliation of a closed payment failed: {Type}", ex.GetType().Name);
            }
        }

        var ids = await _db.Payments
            .Where(p => p.Status == PaymentStatus.Pending && p.Method == PaymentMethod.SslCommerz
                        && p.CreatedAt < cutoff && p.CreatedAt >= oldest
                        && (p.LastCheckedAt == null || p.LastCheckedAt < recheck))
            .OrderBy(p => p.LastCheckedAt ?? p.CreatedAt)
            .Select(p => p.TranId).Take(50).ToListAsync(ct);

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var r = await QueryAsync(id, ct);
                if (r.Status != PaymentStatus.Pending) changed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _db.ChangeTracker.Clear();
                _log.LogError("Reconciliation failed for a payment: {Type}", ex.GetType().Name);
            }
        }
        return changed;
    }

    // ------------------------------------------------------------------------------------------------
    // Reads
    // ------------------------------------------------------------------------------------------------

    public Task<Payment?> GetAsync(int id, CancellationToken ct = default) =>
        _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<Payment?> GetByTranIdAsync(string tranId, CancellationToken ct = default) =>
        _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.TranId == tranId, ct);

    public Task<Payment?> GetForUserAsync(int id, string userId, CancellationToken ct = default) =>
        _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId, ct);

    public async Task<PagedList<PaymentListItem>> SearchAsync(PaymentSearch search, CancellationToken ct = default)
    {
        var page = Math.Max(1, search.Page);
        var size = Math.Clamp(search.PageSize, 1, 100);

        var q = _db.Payments.AsNoTracking().AsQueryable();
        if (search.Status.HasValue) q = q.Where(p => p.Status == search.Status.Value);
        if (search.Purpose.HasValue) q = q.Where(p => p.PurposeType == search.Purpose.Value);
        if (search.Method.HasValue) q = q.Where(p => p.Method == search.Method.Value);
        if (!string.IsNullOrWhiteSpace(search.UserId)) q = q.Where(p => p.UserId == search.UserId);
        if (search.From.HasValue) { var from = BusinessTime.StartOfDayUtc(search.From.Value); q = q.Where(p => p.CreatedAt >= from); }
        if (search.To.HasValue) { var to = BusinessTime.EndOfDayUtcExclusive(search.To.Value); q = q.Where(p => p.CreatedAt < to); }
        if (!string.IsNullOrWhiteSpace(search.Query))
        {
            var term = search.Query.Trim();
            q = q.Where(p => p.TranId.Contains(term) || (p.CustomerName != null && p.CustomerName.Contains(term))
                             || (p.CustomerEmail != null && p.CustomerEmail.Contains(term))
                             || (p.BankTranId != null && p.BankTranId.Contains(term)));
        }

        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(p => new PaymentListItem(p.Id, p.TranId, p.PurposeType, p.PurposeRefId, p.Amount, p.Currency,
                p.Status, p.Method, p.CustomerName, p.CreatedAt, p.PaidAt))
            .ToListAsync(ct);
        return new PagedList<PaymentListItem>(items, page, size, total);
    }

    public async Task<IReadOnlyList<PaymentRefund>> RefundsForPaymentAsync(int paymentId, CancellationToken ct = default) =>
        await _db.PaymentRefunds.AsNoTracking().Where(r => r.PaymentId == paymentId).OrderByDescending(r => r.Id).ToListAsync(ct);

    public Task<BankTransferRecord?> BankTransferForPaymentAsync(int paymentId, CancellationToken ct = default) =>
        _db.BankTransferRecords.AsNoTracking().FirstOrDefaultAsync(r => r.PaymentId == paymentId, ct);

    // ------------------------------------------------------------------------------------------------
    // Admin actions
    // ------------------------------------------------------------------------------------------------

    public async Task<GatewayTestResult> TestConnectionAsync(CancellationToken ct = default)
    {
        var site = await _settings.GetAsync(ct);
        var ps = site.Payment;
        if (string.IsNullOrWhiteSpace(ps.StoreId) || !ps.HasStorePassword)
            return new GatewayTestResult(false, _l["payments.settings.testMissing"]);

        var baseUrl = await BaseUrlAsync(site.Branding.WebsiteUrl);
        var request = new GatewayInitRequest(
            "BKTEST" + PaymentText.RandomHex(5), Math.Max(ps.MinGatewayAmount, 10m), site.Currency.Code,
            baseUrl + "/payments/sslcommerz/success", baseUrl + "/payments/sslcommerz/fail",
            baseUrl + "/payments/sslcommerz/cancel", baseUrl + "/payments/sslcommerz/ipn",
            "Connection test", "Test", "Connection Test",
            string.IsNullOrWhiteSpace(site.Contact.Email) ? "test@example.com" : site.Contact.Email,
            string.IsNullOrWhiteSpace(site.Contact.Phone) ? "01700000000" : site.Contact.Phone,
            DefaultText(site.Contact.Address.En, "N/A"), DefaultText(site.Contact.City, "N/A"), DefaultText(site.Contact.Postcode, "0000"), "0");
        try
        {
            var result = await _gateway.InitSessionAsync(request, ct);
            return result.Success
                ? new GatewayTestResult(true, _l.Get("payments.settings.testOk", ps.GatewayMode))
                : new GatewayTestResult(false, _l.Get("payments.settings.testFailed", PaymentText.Trunc(result.Error, 200) ?? "-"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new GatewayTestResult(false, _l.Get("payments.settings.testFailed", ex.GetType().Name));
        }
    }

    public async Task<PaymentRefund> RecordRefundAsync(int paymentId, decimal amount, string? reason, string actorUserId, CancellationToken ct = default)
    {
        var payment = await _db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId, ct)
                      ?? throw new PaymentValidationException(_l["payments.error.notFound"]);
        if (payment.Status is not (PaymentStatus.Paid or PaymentStatus.Review))
            throw new PaymentValidationException(_l["payments.error.refundStatus"]);

        amount = PaymentText.Money(amount);
        if (amount <= 0m) throw new PaymentValidationException(_l["payments.error.amount"]);

        var already = await _db.PaymentRefunds
            .Where(r => r.PaymentId == paymentId && r.Status != RefundStatus.Failed)
            .SumAsync(r => r.Amount, ct);
        if (already + amount > payment.Amount)
            throw new PaymentValidationException(_l.Get("payments.error.refundTooMuch", (payment.Amount - already).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));

        var refund = new PaymentRefund
        {
            PaymentId = payment.Id,
            Amount = amount,
            Currency = payment.Currency,
            Reason = PaymentText.Trunc(reason?.Trim(), 1000),
            Status = RefundStatus.Requested,
            RequestedByUserId = actorUserId
        };
        _db.PaymentRefunds.Add(refund);
        await _db.SaveChangesAsync(ct);

        if (payment.Method == PaymentMethod.SslCommerz)
        {
            if (string.IsNullOrWhiteSpace(payment.BankTranId))
            {
                refund.Status = RefundStatus.Failed;
                refund.Reason = PaymentText.Trunc((refund.Reason ?? "") + " [no gateway bank transaction id]", 1000);
            }
            else
            {
                GatewayRefundResult r;
                try
                {
                    r = await _gateway.RefundAsync(payment.BankTranId, amount, refund.Reason ?? "Refund", "RF" + refund.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    r = new GatewayRefundResult(false, "failed", null, ex.GetType().Name, null);
                }
                refund.GatewayRefundRef = PaymentText.Trunc(r.RefundRef, 100);
                if (string.Equals(r.Status, "success", StringComparison.OrdinalIgnoreCase)) refund.Status = RefundStatus.Completed;
                else if (string.Equals(r.Status, "processing", StringComparison.OrdinalIgnoreCase)) refund.Status = RefundStatus.Requested;
                else
                {
                    refund.Status = RefundStatus.Failed;
                    refund.Reason = PaymentText.Trunc((refund.Reason ?? "") + " [gateway: " + (r.Error ?? "failed") + "]", 1000);
                }
            }
        }
        else
        {
            refund.Status = RefundStatus.Completed; // bank transfers are returned manually, the admin records it
        }

        var fullyRefunded = false;
        if (refund.Status == RefundStatus.Completed)
        {
            refund.ProcessedAt = DateTime.UtcNow;
            AddLedger(payment, LedgerEntryType.Refunded, LedgerDirection.Debit, amount,
                PaymentText.Trunc(refund.Reason ?? "Refund recorded", 1000), actorUserId);
            var completed = await _db.PaymentRefunds
                .Where(r => r.PaymentId == paymentId && r.Status == RefundStatus.Completed && r.Id != refund.Id)
                .SumAsync(r => r.Amount, ct) + amount;
            if (completed >= payment.Amount)
            {
                fullyRefunded = true;
                payment.Status = PaymentStatus.Refunded;
            }
        }
        await SaveWithConcurrencyAsync(ct);

        if (fullyRefunded && payment.PaidAt.HasValue)
        {
            try { await InvokeHandlersAsync(payment, PaymentStatus.Refunded, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError("Refund notification failed for payment {PaymentId}: {Type}", payment.Id, ex.GetType().Name);
            }
        }
        return refund;
    }

    public async Task<ConfirmPaymentResult> ApproveReviewAsync(int paymentId, string adminUserId, string? note, CancellationToken ct = default)
    {
        var payment = await _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == paymentId, ct)
                      ?? throw new PaymentValidationException(_l["payments.error.notFound"]);
        if (payment.Status != PaymentStatus.Review)
            throw new PaymentValidationException(_l["payments.error.notInReview"]);
        return await SettleAsync(paymentId, new SettleOptions
        {
            Manual = true, ActorUserId = adminUserId, Note = PaymentText.Trunc(note, 900) ?? "Approved after review",
            ValId = payment.ValId, BankTranId = payment.BankTranId
        }, ct);
    }

    public async Task<ConfirmPaymentResult> RejectReviewAsync(int paymentId, string adminUserId, string? note, CancellationToken ct = default)
    {
        var payment = await _db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId, ct)
                      ?? throw new PaymentValidationException(_l["payments.error.notFound"]);
        if (payment.Status != PaymentStatus.Review)
            throw new PaymentValidationException(_l["payments.error.notInReview"]);
        payment.Status = PaymentStatus.Failed;
        payment.FailureReason = PaymentText.Trunc("Rejected after review" + (string.IsNullOrWhiteSpace(note) ? "" : ": " + note.Trim()), 500);
        AddLedger(payment, LedgerEntryType.Failed, LedgerDirection.None, payment.Amount, payment.FailureReason, adminUserId);
        await SaveWithConcurrencyAsync(ct);
        return Result(payment, true, null);
    }

    /// <summary>Used by the bank transfer service: marks the payment Paid through the shared settlement path.</summary>
    internal Task<ConfirmPaymentResult> SettleManuallyAsync(
        int paymentId, string actorUserId, string? note, Action? inTransaction, CancellationToken ct) =>
        SettleAsync(paymentId, new SettleOptions
        {
            Manual = true, ActorUserId = actorUserId, Note = PaymentText.Trunc(note, 900) ?? "Confirmed manually",
            InTransaction = inTransaction
        }, ct);

    // ------------------------------------------------------------------------------------------------
    // Settlement core
    // ------------------------------------------------------------------------------------------------

    private sealed class SettleOptions
    {
        public bool Manual { get; init; }
        public string? ActorUserId { get; init; }
        public string? Note { get; init; }
        public string? ValId { get; init; }
        public string? BankTranId { get; init; }
        public Action<Payment>? Apply { get; init; }
        public Action? InTransaction { get; init; }
    }

    /// <summary>
    /// Marks a payment Paid exactly once. Everything (status, ledger, purpose handlers) happens in one database
    /// transaction. The payment row is saved first, so a concurrent confirmation fails on the concurrency
    /// token before any handler runs; a handler failure rolls everything back and the payment stays pending.
    /// </summary>
    private async Task<ConfirmPaymentResult> SettleAsync(int paymentId, SettleOptions o, CancellationToken ct)
    {
        try
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                // A retried attempt must not duplicate ledger rows that were never saved.
                foreach (var e in _db.ChangeTracker.Entries<PaymentLedgerEntry>().Where(x => x.State == EntityState.Added).ToList())
                    e.State = EntityState.Detached;

                await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;

                var payment = await _db.Payments.FirstAsync(p => p.Id == paymentId, ct);
                await _db.Entry(payment).ReloadAsync(ct);
                if (payment.Status is PaymentStatus.Paid or PaymentStatus.Refunded) return Already(payment);

                // Unique gateway references: one val_id / bank_tran_id can settle one payment only.
                var valId = o.ValId;
                var bankTranId = o.BankTranId;
                if (!string.IsNullOrWhiteSpace(valId) || !string.IsNullOrWhiteSpace(bankTranId))
                {
                    var duplicate = await _db.Payments.AnyAsync(p => p.Id != payment.Id &&
                        ((valId != null && p.ValId == valId) || (bankTranId != null && p.BankTranId == bankTranId)), ct);
                    if (duplicate)
                    {
                        payment.Status = PaymentStatus.Review;
                        payment.FailureReason = "Duplicate gateway reference (val_id or bank_tran_id already used)";
                        AddLedger(payment, LedgerEntryType.ReviewFlagged, LedgerDirection.None, payment.Amount, payment.FailureReason);
                        await _db.SaveChangesAsync(ct);
                        if (tx != null) await tx.CommitAsync(ct);
                        return Result(payment, false, _l["payments.result.review"]);
                    }
                }

                var previousStatus = payment.Status;
                o.Apply?.Invoke(payment);
                payment.Status = PaymentStatus.Paid;
                payment.PaidAt = DateTime.UtcNow;
                payment.FailureReason = null;

                if (o.Manual)
                {
                    AddLedger(payment, LedgerEntryType.ManualConfirmed, LedgerDirection.Credit, payment.Amount, o.Note, o.ActorUserId);
                }
                else
                {
                    AddLedger(payment, LedgerEntryType.Validated, LedgerDirection.None, payment.Amount, o.Note);
                    AddLedger(payment, LedgerEntryType.Paid, LedgerDirection.Credit, payment.Amount, "Payment received");
                }
                o.InTransaction?.Invoke();

                await _db.SaveChangesAsync(ct); // concurrency token check happens here, before any handler runs
                try
                {
                    await InvokeHandlersAsync(payment, PaymentStatus.Paid, ct);
                }
                catch when (tx == null)
                {
                    // Providers without transactions cannot roll back: compensate so the payment is retried later.
                    payment.Status = previousStatus;
                    payment.PaidAt = null;
                    AddLedger(payment, LedgerEntryType.Adjustment, LedgerDirection.None, 0m, "Settlement failed; payment returned to its previous state for retry");
                    await _db.SaveChangesAsync(CancellationToken.None);
                    throw;
                }
                if (tx != null) await tx.CommitAsync(ct);

                return new ConfirmPaymentResult(true, PaymentStatus.Paid, payment.Id, false, null, payment.PurposeType, payment.PurposeRefId);
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();
            var current = await _db.Payments.AsNoTracking().FirstAsync(p => p.Id == paymentId, ct);
            return Already(current);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Settlement failed for payment {PaymentId}; it stays pending and will be retried", paymentId);
            _db.ChangeTracker.Clear();
            var current = await _db.Payments.AsNoTracking().FirstAsync(p => p.Id == paymentId, ct);
            return Result(current, false, _l["payments.error.settlementFailed"]);
        }
    }

    private async Task InvokeHandlersAsync(Payment payment, PaymentStatus status, CancellationToken ct)
    {
        // Resolved lazily: the handlers (M6/M8/M9) depend on services that themselves start payments.
        var handlers = _services.GetServices<IPaymentSettlementHandler>().Where(h => h.Purpose == payment.PurposeType).ToList();
        if (handlers.Count == 0)
        {
            _log.LogWarning("No settlement handler is registered for purpose {Purpose} (payment {PaymentId})", payment.PurposeType, payment.Id);
            return;
        }
        var settlement = new PaymentSettlement(payment.Id, payment.TranId, payment.PurposeType, payment.PurposeRefId,
            payment.Amount, payment.Currency, payment.UserId, status);
        foreach (var h in handlers) await h.HandleAsync(settlement, ct);
    }

    // ------------------------------------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------------------------------------

    private static void ApplyGatewayFields(Payment p, GatewayValidation v, string valId)
    {
        p.ValId = PaymentText.Trunc(valId, 100);
        p.BankTranId = PaymentText.Trunc(v.BankTranId, 100);
        p.CardType = PaymentText.Trunc(v.CardType, 50);
        p.GatewayStatus = PaymentText.Trunc(v.Status, 30);
        p.StoreAmount = v.StoreAmount;
        p.RiskLevel = v.RiskLevel;
        p.RiskTitle = PaymentText.Trunc(v.RiskTitle, 200);
        p.RawValidationJson = PaymentText.Trunc(v.RawJson, RawJsonMax);
    }

    private static PaymentStatus MapFailedStatus(string? status) =>
        string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase) ? PaymentStatus.Cancelled
        : string.Equals(status, "EXPIRED", StringComparison.OrdinalIgnoreCase) ? PaymentStatus.Expired
        : PaymentStatus.Failed;

    private static ConfirmPaymentResult Already(Payment p) =>
        new(p.Status is PaymentStatus.Paid or PaymentStatus.Refunded, p.Status, p.Id, true, null, p.PurposeType, p.PurposeRefId);

    private static ConfirmPaymentResult Result(Payment p, bool success, string? message) =>
        new(success, p.Status, p.Id, false, message, p.PurposeType, p.PurposeRefId);

    private async Task SaveWithConcurrencyAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another worker updated the same payment (IPN vs redirect vs reconciliation). Their write wins.
            _db.ChangeTracker.Clear();
        }
    }

    /// <summary>True when an admin (not the gateway or a job) recorded the payment as Failed, i.e. rejected it after review.</summary>
    private Task<bool> IsAdminRejectedAsync(int paymentId, CancellationToken ct) =>
        _db.PaymentLedgerEntries.AsNoTracking().AnyAsync(l =>
            l.PaymentId == paymentId && l.EntryType == LedgerEntryType.Failed && l.ActorUserId != null, ct);

    /// <summary>Moves a not-yet-settled payment to Review with a ledger entry so it shows up in the admin review queue.</summary>
    private async Task<bool> FlagReviewAsync(string tranId, string reason, CancellationToken ct)
    {
        var payment = await _db.Payments.FirstOrDefaultAsync(p => p.TranId == tranId, ct);
        if (payment == null || payment.Status is PaymentStatus.Paid or PaymentStatus.Refunded or PaymentStatus.Review) return false;
        payment.Status = PaymentStatus.Review;
        payment.FailureReason = PaymentText.Trunc(reason, 500);
        AddLedger(payment, LedgerEntryType.ReviewFlagged, LedgerDirection.None, payment.Amount, payment.FailureReason);
        await SaveWithConcurrencyAsync(ct);
        _log.LogWarning("Payment {PaymentId} flagged for review: {Reason}", payment.Id, reason);
        return true;
    }

    internal void AddLedger(Payment p, LedgerEntryType type, LedgerDirection direction, decimal amount, string? note, string? actor = null)
    {
        _db.PaymentLedgerEntries.Add(new PaymentLedgerEntry
        {
            PaymentId = p.Id == 0 ? null : p.Id,
            TranId = p.TranId,
            EntryType = type,
            Direction = direction,
            Amount = amount,
            Currency = p.Currency,
            UserId = p.UserId,
            PurposeType = p.PurposeType,
            PurposeRefId = p.PurposeRefId,
            ActorUserId = actor,
            Note = PaymentText.Trunc(note, 1000),
            MetadataJson = JsonSerializer.Serialize(new { method = p.Method.ToString(), status = p.Status.ToString() })
        });
    }

    private static string DefaultText(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    /// <summary>The gateway accepts at most 50 characters; never send a truncated (invalid) address.</summary>
    internal static string GatewayEmail(string? customer, string? fallback)
    {
        var e = customer?.Trim();
        if (!string.IsNullOrEmpty(e) && e.Length <= 50) return e;
        var f = fallback?.Trim();
        return !string.IsNullOrEmpty(f) && f.Length <= 50 ? f : "noreply@example.com";
    }

    private static string NewTranId(PaymentPurposeType purpose)
    {
        var code = purpose switch
        {
            PaymentPurposeType.Deposit => "D",
            PaymentPurposeType.Full => "F",
            PaymentPurposeType.Installment => "I",
            PaymentPurposeType.Rent => "R",
            PaymentPurposeType.Service => "S",
            _ => "X"
        };
        // BK + purpose + yyMMdd + 20 hex (80 random bits, unguessable) = 29 characters (SSLCommerz allows 30).
        return $"BK{code}{DateTime.UtcNow:yyMMdd}{PaymentText.RandomHex(10)}";
    }

    private static bool IsTrustedGatewayUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        var host = uri.Host;
        return host.Equals("sslcommerz.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".sslcommerz.com", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Public base URL used for gateway callbacks. Prefer the configured value (Payments:PublicBaseUrl) in production.</summary>
    private Task<string> BaseUrlAsync(string? brandingUrl)
    {
        var configured = _config["Payments:PublicBaseUrl"];
        if (Uri.TryCreate(configured, UriKind.Absolute, out var cfg) && (cfg.Scheme == Uri.UriSchemeHttps || cfg.Scheme == Uri.UriSchemeHttp))
            return Task.FromResult(cfg.GetLeftPart(UriPartial.Authority));

        var req = _http.HttpContext?.Request;
        if (req != null && req.Host.HasValue)
            return Task.FromResult($"{req.Scheme}://{req.Host}");

        if (Uri.TryCreate(brandingUrl, UriKind.Absolute, out var site))
            return Task.FromResult(site.GetLeftPart(UriPartial.Authority));
        return Task.FromResult("https://localhost");
    }
}
