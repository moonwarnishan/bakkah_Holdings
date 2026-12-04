using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Services.Payments;

namespace BakkahHolding.Tests;

/// <summary>Scriptable gateway used instead of the real SSLCommerz client.</summary>
internal sealed class FakeGateway : ISslCommerzGateway
{
    public bool InitSucceeds { get; set; } = true;
    public List<GatewayInitRequest> InitRequests { get; } = new();
    public Dictionary<string, GatewayValidation> Validations { get; } = new();
    public Dictionary<string, GatewayQueryResult> Queries { get; } = new();
    public GatewayRefundResult Refund { get; set; } = new(true, "success", "REF1", null, null);
    public int ValidateCalls { get; private set; }

    public Task<GatewayInitResult> InitSessionAsync(GatewayInitRequest request, CancellationToken ct = default)
    {
        InitRequests.Add(request);
        return Task.FromResult(InitSucceeds
            ? new GatewayInitResult(true, "SESSION-" + request.TranId, "https://sandbox.sslcommerz.com/EasyCheckOut/" + request.TranId, null, "{}")
            : new GatewayInitResult(false, null, null, "Store Credential Error", "{}"));
    }

    public Task<GatewayValidation> ValidateAsync(string valId, CancellationToken ct = default)
    {
        ValidateCalls++;
        return Task.FromResult(Validations.TryGetValue(valId, out var v)
            ? v
            : new GatewayValidation(true, "INVALID_TRANSACTION", null, valId, null, null, null, null, null, null, null, null, "{}"));
    }

    public Task<GatewayQueryResult> QueryByTranIdAsync(string tranId, CancellationToken ct = default) =>
        Task.FromResult(Queries.TryGetValue(tranId, out var q) ? q : new GatewayQueryResult(true, false, null, null, null, null, null, "{}"));

    public Task<GatewayQueryResult> QueryBySessionAsync(string sessionKey, CancellationToken ct = default) =>
        Task.FromResult(new GatewayQueryResult(true, false, null, null, null, null, null, "{}"));

    public Task<GatewayRefundResult> RefundAsync(string bankTranId, decimal amount, string remarks, string referenceId, CancellationToken ct = default) =>
        Task.FromResult(Refund);

    public static GatewayValidation Valid(string tranId, string valId, decimal amount, string currency = "BDT", int risk = 0, string bankTran = "BANK1") =>
        new(true, "VALID", tranId, valId, amount, currency, bankTran, "VISA", amount, risk, risk == 1 ? "Risky" : "Safe", null, "{\"status\":\"VALID\"}");
}

/// <summary>Records every settlement it receives (stands in for the M6/M8/M9 handlers).</summary>
internal sealed class RecordingHandler : IPaymentSettlementHandler
{
    public RecordingHandler(PaymentPurposeType purpose, List<PaymentSettlement> log) { Purpose = purpose; Log = log; }
    public PaymentPurposeType Purpose { get; }
    public List<PaymentSettlement> Log { get; }
    public bool Throw { get; set; }

    public Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default)
    {
        if (Throw) throw new InvalidOperationException("handler failed");
        Log.Add(settlement);
        return Task.CompletedTask;
    }
}

public class PaymentsTests
{
    private static (WebApplicationFactory<Program> Factory, FakeGateway Gateway, List<PaymentSettlement> Settled, RecordingHandler ServiceHandler)
        Create(BakkahWebFactory root)
    {
        var gateway = new FakeGateway();
        var settled = new List<PaymentSettlement>();
        var serviceHandler = new RecordingHandler(PaymentPurposeType.Service, settled);
        var factory = root.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<ISslCommerzGateway>();
            s.AddSingleton<ISslCommerzGateway>(gateway);
            s.AddSingleton<IPaymentSettlementHandler>(serviceHandler);
            s.AddSingleton<IPaymentSettlementHandler>(new RecordingHandler(PaymentPurposeType.Deposit, settled));
        }));
        return (factory, gateway, settled, serviceHandler);
    }

    private static async Task ConfigureGatewayAsync(IServiceProvider sp, string max = "500000")
    {
        var settings = sp.GetRequiredService<ISiteSettings>();
        await settings.SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Payment.GatewayEnabled] = "true",
            [SettingKeys.Payment.StoreId] = "teststore",
            [SettingKeys.Payment.MaxGatewayAmount] = max,
            [SettingKeys.Payment.MinGatewayAmount] = "10",
        });
        await settings.SetSslCommerzStorePasswordAsync("test-store-password");
    }

    private static CreatePaymentRequest Request(decimal amount = 1500m, PaymentPurposeType purpose = PaymentPurposeType.Service, int refId = 42) =>
        new(purpose, refId, amount, "BDT", "user-1", "Test User", "user@example.com", "01700000000", "AC servicing");

    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Create_session_rejects_over_cap_and_unconfigured_gateway_and_never_calls_the_gateway()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, _, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        // Not configured yet
        var off = await payments.CreateSessionAsync(Request());
        Assert.False(off.Success);
        Assert.Empty(gateway.InitRequests);

        await ConfigureGatewayAsync(scope.ServiceProvider);

        var over = await payments.CreateSessionAsync(Request(500000.01m));
        Assert.False(over.Success);
        Assert.True(over.ExceedsGatewayCap);

        var zero = await payments.CreateSessionAsync(Request(0m));
        Assert.False(zero.Success);
        var below = await payments.CreateSessionAsync(Request(5m));
        Assert.False(below.Success);
        Assert.Empty(gateway.InitRequests);
    }

    [Fact]
    public async Task Create_session_stores_payment_and_returns_trusted_redirect()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, _, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var a = await payments.CreateSessionAsync(Request(1500.456m));
        var b = await payments.CreateSessionAsync(Request(1500m));

        Assert.True(a.Success);
        Assert.StartsWith("https://sandbox.sslcommerz.com/", a.RedirectUrl);
        Assert.NotEqual(a.TranId, b.TranId); // a new tran_id for every attempt
        Assert.True(a.TranId.Length <= 30);

        var stored = await payments.GetAsync(a.PaymentId);
        Assert.Equal(1500.46m, stored!.Amount); // rounded to 2 decimals
        Assert.Equal(PaymentStatus.Pending, stored.Status);
        Assert.Equal("user-1", stored.UserId);
        Assert.Equal(a.PaymentId.ToString(), gateway.InitRequests[0].ReferenceValue);
        Assert.EndsWith("/payments/sslcommerz/ipn", gateway.InitRequests[0].IpnUrl);

        var ledger = scope.ServiceProvider.GetRequiredService<IPaymentLedgerService>();
        Assert.Contains(await ledger.ForPaymentAsync(a.PaymentId), e => e.EntryType == LedgerEntryType.Initiated);
    }

    [Fact]
    public async Task Gateway_init_failure_marks_payment_failed()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, _, _) = Create(root);
        gateway.InitSucceeds = false;
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var result = await payments.CreateSessionAsync(Request());

        Assert.False(result.Success);
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(PaymentStatus.Failed, (await db.Payments.SingleAsync()).Status);
    }

    [Fact]
    public async Task Confirm_is_idempotent_validates_with_gateway_and_settles_exactly_once()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var session = await payments.CreateSessionAsync(Request(2500m));
        gateway.Validations["VAL1"] = FakeGateway.Valid(session.TranId, "VAL1", 2500m);

        var cb = new GatewayCallback("success", session.TranId, "VAL1", "VALID", "2500.00", "BDT", "BANK1", "{}");
        var first = await payments.ConfirmPaymentAsync(session.TranId, cb);
        var second = await payments.ConfirmPaymentAsync(session.TranId, cb);

        Assert.True(first.Success);
        Assert.Equal(PaymentStatus.Paid, first.Status);
        Assert.False(first.AlreadyProcessed);
        Assert.True(second.AlreadyProcessed);
        Assert.Single(settled);
        Assert.Equal(PaymentPurposeType.Service, settled[0].Purpose);
        Assert.Equal(42, settled[0].PurposeRefId);
        Assert.Equal(2500m, settled[0].Amount);
        Assert.Equal(1, gateway.ValidateCalls); // the second call returned before reaching the gateway

        var ledger = await scope.ServiceProvider.GetRequiredService<IPaymentLedgerService>().ForPaymentAsync(session.PaymentId);
        Assert.Single(ledger, e => e.EntryType == LedgerEntryType.Paid && e.Direction == LedgerDirection.Credit && e.Amount == 2500m);
    }

    [Fact]
    public async Task Confirm_ignores_posted_values_and_goes_to_review_on_amount_or_currency_mismatch()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var amountMismatch = await payments.CreateSessionAsync(Request(3000m));
        gateway.Validations["V-A"] = FakeGateway.Valid(amountMismatch.TranId, "V-A", 10m); // customer paid only 10
        var r1 = await payments.ConfirmPaymentAsync(amountMismatch.TranId, new GatewayCallback("success", amountMismatch.TranId, "V-A", "VALID", "3000.00", "BDT", null, "{}"));

        var currencyMismatch = await payments.CreateSessionAsync(Request(3000m, refId: 43));
        gateway.Validations["V-C"] = FakeGateway.Valid(currencyMismatch.TranId, "V-C", 3000m, currency: "USD");
        var r2 = await payments.ConfirmPaymentAsync(currencyMismatch.TranId, new GatewayCallback("success", currencyMismatch.TranId, "V-C", "VALID", "3000.00", "BDT", null, "{}"));

        Assert.Equal(PaymentStatus.Review, r1.Status);
        Assert.Equal(PaymentStatus.Review, r2.Status);
        Assert.Empty(settled);
    }

    [Fact]
    public async Task Confirm_never_trusts_a_val_id_that_belongs_to_another_transaction()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var victim = await payments.CreateSessionAsync(Request(5000m));
        var attacker = await payments.CreateSessionAsync(Request(5000m, refId: 99));
        gateway.Validations["ATTACKER-VAL"] = FakeGateway.Valid(attacker.TranId, "ATTACKER-VAL", 5000m);

        // The attacker replays their own valid val_id against the victim's tran_id.
        var result = await payments.ConfirmPaymentAsync(victim.TranId, new GatewayCallback("success", victim.TranId, "ATTACKER-VAL", "VALID", "5000.00", "BDT", null, "{}"));

        Assert.False(result.Success);
        Assert.Equal(PaymentStatus.Pending, result.Status);
        Assert.Empty(settled);
    }

    [Fact]
    public async Task Risky_payment_goes_to_review_then_admin_can_approve_it_once()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var admin = scope.ServiceProvider.GetRequiredService<IPaymentAdminService>();

        var s = await payments.CreateSessionAsync(Request(900m));
        gateway.Validations["V-R"] = FakeGateway.Valid(s.TranId, "V-R", 900m, risk: 1);
        var result = await payments.ConfirmPaymentAsync(s.TranId, new GatewayCallback("ipn", s.TranId, "V-R", "VALID", "900.00", "BDT", null, "{}"));

        Assert.Equal(PaymentStatus.Review, result.Status);
        Assert.Empty(settled);

        var approved = await admin.ApproveReviewAsync(s.PaymentId, "admin-1", "checked with the gateway");
        var again = await admin.ApproveReviewAsync(s.PaymentId, "admin-1", null).ContinueWith(t => t.IsFaulted);

        Assert.Equal(PaymentStatus.Paid, approved.Status);
        Assert.True(again); // second approval refused (no longer in review)
        Assert.Single(settled);
        var ledger = await scope.ServiceProvider.GetRequiredService<IPaymentLedgerService>().ForPaymentAsync(s.PaymentId);
        Assert.Contains(ledger, e => e.EntryType == LedgerEntryType.ManualConfirmed && e.ActorUserId == "admin-1");
    }

    [Fact]
    public async Task One_val_id_can_settle_only_one_payment()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var one = await payments.CreateSessionAsync(Request(1000m));
        var two = await payments.CreateSessionAsync(Request(1000m, refId: 44));
        gateway.Validations["SHARED"] = FakeGateway.Valid(one.TranId, "SHARED", 1000m);
        await payments.ConfirmPaymentAsync(one.TranId, new GatewayCallback("success", one.TranId, "SHARED", "VALID", null, null, null, "{}"));

        gateway.Validations["SHARED"] = FakeGateway.Valid(two.TranId, "SHARED", 1000m);
        var dup = await payments.ConfirmPaymentAsync(two.TranId, new GatewayCallback("success", two.TranId, "SHARED", "VALID", null, null, null, "{}"));

        Assert.Equal(PaymentStatus.Review, dup.Status);
        Assert.Single(settled);
    }

    [Fact]
    public async Task Failed_handler_rolls_back_so_payment_stays_pending_and_retries_later()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, handler) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var s = await payments.CreateSessionAsync(Request(700m));
        gateway.Validations["V-H"] = FakeGateway.Valid(s.TranId, "V-H", 700m);
        var cb = new GatewayCallback("ipn", s.TranId, "V-H", "VALID", null, null, null, "{}");

        handler.Throw = true;
        var failed = await payments.ConfirmPaymentAsync(s.TranId, cb);
        Assert.False(failed.Success);

        handler.Throw = false;
        var retried = await payments.ConfirmPaymentAsync(s.TranId, cb);
        Assert.True(retried.Success);
        Assert.Equal(PaymentStatus.Paid, retried.Status);
        Assert.Single(settled);
    }

    [Fact]
    public async Task Fail_or_cancel_never_downgrades_a_paid_payment_but_a_late_payment_can_still_confirm()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var paid = await payments.CreateSessionAsync(Request(800m));
        gateway.Validations["V-P"] = FakeGateway.Valid(paid.TranId, "V-P", 800m);
        await payments.ConfirmPaymentAsync(paid.TranId, new GatewayCallback("success", paid.TranId, "V-P", "VALID", null, null, null, "{}"));
        var afterFail = await payments.MarkNotCompletedAsync(paid.TranId, PaymentStatus.Failed, "late fail callback");
        Assert.Equal(PaymentStatus.Paid, afterFail.Status);

        var late = await payments.CreateSessionAsync(Request(600m, refId: 50));
        await payments.MarkNotCompletedAsync(late.TranId, PaymentStatus.Cancelled, "cancelled");
        Assert.Equal(PaymentStatus.Cancelled, (await payments.GetAsync(late.PaymentId))!.Status);
        gateway.Validations["V-L"] = FakeGateway.Valid(late.TranId, "V-L", 600m, bankTran: "BANK-L");
        var recovered = await payments.ConfirmPaymentAsync(late.TranId, new GatewayCallback("ipn", late.TranId, "V-L", "VALID", null, null, null, "{}"));
        Assert.Equal(PaymentStatus.Paid, recovered.Status);
        Assert.Equal(2, settled.Count);
    }

    [Fact]
    public async Task Reconciliation_confirms_pending_payments_the_gateway_reports_as_paid()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var s = await payments.CreateSessionAsync(Request(1200m));
        var p = await db.Payments.SingleAsync();
        p.CreatedAt = DateTime.UtcNow.AddMinutes(-20); // old enough to be reconciled
        await db.SaveChangesAsync();

        gateway.Queries[s.TranId] = new GatewayQueryResult(true, true, "VALID", s.TranId, "V-Q", "BANK-Q", null, "{}");
        gateway.Validations["V-Q"] = FakeGateway.Valid(s.TranId, "V-Q", 1200m, bankTran: "BANK-Q");

        var changed = await payments.ReconcilePendingAsync();

        Assert.Equal(1, changed);
        Assert.Equal(PaymentStatus.Paid, (await payments.GetAsync(s.PaymentId))!.Status);
        Assert.Single(settled);
    }

    [Fact]
    public async Task Reconciliation_expires_sessions_that_were_never_paid()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, _, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var s = await payments.CreateSessionAsync(Request(1200m));
        var p = await db.Payments.SingleAsync();
        p.CreatedAt = DateTime.UtcNow.AddHours(-3);
        p.ExpiresAt = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();

        await payments.ReconcilePendingAsync();

        Assert.Equal(PaymentStatus.Expired, (await payments.GetAsync(s.PaymentId))!.Status);
        Assert.Empty(settled);
    }

    [Fact]
    public async Task Refund_is_a_plain_record_limited_to_the_paid_amount()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, _, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var s = await payments.CreateSessionAsync(Request(1000m));
        gateway.Validations["V-F"] = FakeGateway.Valid(s.TranId, "V-F", 1000m);
        await payments.ConfirmPaymentAsync(s.TranId, new GatewayCallback("success", s.TranId, "V-F", "VALID", null, null, null, "{}"));

        await Assert.ThrowsAsync<PaymentValidationException>(() => payments.RecordRefundAsync(s.PaymentId, 1000.01m, "too much", "admin-1"));

        var partial = await payments.RecordRefundAsync(s.PaymentId, 400m, "goodwill", "admin-1");
        Assert.Equal(RefundStatus.Completed, partial.Status);
        Assert.Equal(PaymentStatus.Paid, (await payments.GetAsync(s.PaymentId))!.Status);

        await payments.RecordRefundAsync(s.PaymentId, 600m, "rest", "admin-1");
        Assert.Equal(PaymentStatus.Refunded, (await payments.GetAsync(s.PaymentId))!.Status);

        var ledger = await scope.ServiceProvider.GetRequiredService<IPaymentLedgerService>().ForPaymentAsync(s.PaymentId);
        Assert.Equal(2, ledger.Count(e => e.EntryType == LedgerEntryType.Refunded && e.Direction == LedgerDirection.Debit));
    }

    [Fact]
    public async Task Ledger_is_append_only()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, _, _, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<IPaymentLedgerService>();
        await ledger.AppendAsync(new PaymentLedgerEntry { EntryType = LedgerEntryType.Adjustment, Amount = 5m, Note = "test" });

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.PaymentLedgerEntries.SingleAsync();
        row.Amount = 99m;
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
    }

    // ---- bank transfers ---------------------------------------------------------------------------

    private static async Task<int> AddBookingAsync(IServiceProvider sp, string userId, decimal total)
    {
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var booking = new Booking
        {
            ReferenceNo = "BK-TEST-1", PropertyId = 1, UserId = userId, Status = BookingStatus.Pending,
            PaymentMode = BookingPaymentMode.Full, TotalPrice = total, Currency = "BDT"
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    [Fact]
    public async Task Bank_transfer_flow_enforces_ownership_amount_and_unique_reference_then_settles_on_confirm()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, _, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        var transfers = scope.ServiceProvider.GetRequiredService<IBankTransferService>();
        var bookingId = await AddBookingAsync(scope.ServiceProvider, "owner-1", 800000m); // above the gateway cap

        SubmitBankTransferRequest Req(string user, decimal amount, string reference, int refId) =>
            new(PaymentPurposeType.Full, refId, amount, "BDT", user, "City Bank", "Owner", reference, DateTime.UtcNow.Date, null, null);

        // someone else's booking (IDOR) and more than owed are refused
        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.SubmitAsync(Req("intruder", 800000m, "REF-X", bookingId)));
        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.SubmitAsync(Req("owner-1", 900000m, "REF-X", bookingId)));
        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.SubmitAsync(Req("owner-1", 800000m, "  ", bookingId)));

        var record = await transfers.SubmitAsync(Req("owner-1", 800000m, "REF-1", bookingId));
        Assert.Equal(BankTransferStatus.Submitted, record.Status);
        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.SubmitAsync(Req("owner-1", 1000m, "REF-1", bookingId)));

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var payment = await db.Payments.SingleAsync();
        Assert.Equal(PaymentMethod.BankTransfer, payment.Method);
        Assert.Equal(PaymentStatus.Pending, payment.Status);

        // No handler is registered for Full in this test; settlement still succeeds and the record is confirmed.
        var confirmed = await transfers.ConfirmAsync(record.Id, "admin-1", "matched statement");
        Assert.True(confirmed.Success);
        Assert.Equal(PaymentStatus.Paid, confirmed.Status);
        Assert.Equal(BankTransferStatus.Confirmed, (await transfers.GetAsync(record.Id))!.Status);

        var again = await transfers.ConfirmAsync(record.Id, "admin-1", null);
        Assert.True(again.AlreadyProcessed);
        Assert.Empty(settled); // Full has no recording handler here, Deposit/Service do
    }

    [Fact]
    public async Task Bank_transfer_confirm_notifies_the_purpose_handler_and_reject_fails_the_payment()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, _, settled, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        var transfers = scope.ServiceProvider.GetRequiredService<IBankTransferService>();
        var bookingId = await AddBookingAsync(scope.ServiceProvider, "owner-2", 600000m);

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var b = await db.Bookings.SingleAsync();
        b.DepositAmount = 100000m;
        await db.SaveChangesAsync();

        var ok = await transfers.SubmitAsync(new SubmitBankTransferRequest(PaymentPurposeType.Deposit, bookingId, 100000m, "BDT", "owner-2", null, "Owner", "DEP-1", null, null, null));
        await transfers.ConfirmAsync(ok.Id, "admin-1", null);
        Assert.Single(settled);
        Assert.Equal(PaymentPurposeType.Deposit, settled[0].Purpose);
        Assert.Equal(bookingId, settled[0].PurposeRefId);

        var bad = await transfers.SubmitAsync(new SubmitBankTransferRequest(PaymentPurposeType.Full, bookingId, 5000m, "BDT", "owner-2", null, "Owner", "DEP-2", null, null, null));
        await transfers.RejectAsync(bad.Id, "admin-1", "no matching deposit");
        Assert.Equal(BankTransferStatus.Rejected, (await transfers.GetAsync(bad.Id))!.Status);
        Assert.Equal(PaymentStatus.Failed, (await db.Payments.AsNoTracking().SingleAsync(p => p.Id == bad.PaymentId)).Status);
        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.ConfirmAsync(bad.Id, "admin-1", null));
    }

    [Fact]
    public async Task Bank_transfer_rejects_unsafe_receipt_names()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, _, _, _) = Create(root);
        using var scope = factory.Services.CreateScope();
        var transfers = scope.ServiceProvider.GetRequiredService<IBankTransferService>();
        var bookingId = await AddBookingAsync(scope.ServiceProvider, "owner-3", 1000m);

        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.SubmitAsync(
            new SubmitBankTransferRequest(PaymentPurposeType.Full, bookingId, 1000m, "BDT", "owner-3", null, null, "R-1", null, "..\\..\\web.config", null)));
    }

    // ---- HTTP: callbacks and protection -----------------------------------------------------------

    [Fact]
    public async Task Callback_endpoints_accept_post_without_csrf_and_redirect_to_the_owner_only_result_page()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway, settled, _) = Create(root);
        using (var scope = factory.Services.CreateScope())
            await ConfigureGatewayAsync(scope.ServiceProvider);

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Unknown transaction: nothing happens, no error
        var unknown = await client.PostAsync("/payments/sslcommerz/ipn", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["tran_id"] = "BKS000000000000AAAA", ["status"] = "VALID", ["val_id"] = "V-U"
        }));
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);

        // A real payment confirmed through the IPN endpoint (server side validation decides, not the post)
        string tranId; int paymentId;
        using (var scope = factory.Services.CreateScope())
        {
            var s = await scope.ServiceProvider.GetRequiredService<IPaymentService>().CreateSessionAsync(Request(1800m));
            tranId = s.TranId; paymentId = s.PaymentId;
            gateway.Validations["V-IPN"] = FakeGateway.Valid(tranId, "V-IPN", 1800m);
        }
        var ipn = await client.PostAsync("/payments/sslcommerz/ipn", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["tran_id"] = tranId, ["status"] = "VALID", ["val_id"] = "V-IPN", ["amount"] = "1.00"
        }));
        Assert.Equal(HttpStatusCode.OK, ipn.StatusCode);
        Assert.Single(settled);

        // The browser fail callback arriving afterwards cannot undo it; the browser is redirected
        var fail = await client.PostAsync("/payments/sslcommerz/fail", new FormUrlEncodedContent(new Dictionary<string, string> { ["tran_id"] = tranId }));
        Assert.Equal(HttpStatusCode.Redirect, fail.StatusCode);
        Assert.Equal("/payments/result/" + tranId, fail.Headers.Location!.OriginalString);
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(PaymentStatus.Paid, (await scope.ServiceProvider.GetRequiredService<IPaymentService>().GetAsync(paymentId))!.Status);

        // The result page itself needs a signed-in owner
        var result = await client.GetAsync("/payments/result/" + tranId);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Contains("Login", result.Headers.Location!.OriginalString, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/Admin/Payments")]
    [InlineData("/Admin/BankTransfers")]
    [InlineData("/Admin/PaymentLedger")]
    [InlineData("/Admin/PaymentSettings")]
    [InlineData("/User/Payments")]
    public async Task Admin_and_customer_payment_screens_require_sign_in(string url)
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var client = root.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, response.StatusCode.ToString());
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- gateway client: parsing and secret handling ----------------------------------------------

    private sealed class StubHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, string> Respond { get; set; } = _ => "{}";
        public List<string> Urls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Respond(request)) });
        }
    }

    [Fact]
    public async Task Gateway_client_uses_the_configured_host_parses_validation_and_redacts_the_password()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var scope = root.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();

        var handler = new StubHandler
        {
            // a hostile/echoing response that contains the store password
            Respond = _ => "{\"status\":\"VALID\",\"tran_id\":\"T1\",\"val_id\":\"V1\",\"amount\":\"100.00\",\"currency_type\":\"BDT\"," +
                           "\"currency_amount\":\"100.00\",\"currency\":\"BDT\",\"bank_tran_id\":\"B1\",\"risk_level\":\"1\",\"echo\":\"test-store-password\"}"
        };
        var client = new SslCommerzClient(new HttpClient(handler), settings, NullLogger<SslCommerzClient>.Instance);

        var v = await client.ValidateAsync("V1");

        Assert.True(v.Reachable);
        Assert.True(v.IsValidStatus);
        Assert.Equal("T1", v.TranId);
        Assert.Equal(100.00m, v.Amount);
        Assert.Equal("BDT", v.Currency);
        Assert.Equal(1, v.RiskLevel);
        Assert.DoesNotContain("test-store-password", v.RawJson);
        Assert.StartsWith("https://sandbox.sslcommerz.com/validator/api/validationserverAPI.php?", handler.Urls[0]);
    }

    [Fact]
    public async Task Gateway_client_switches_to_the_live_host_and_reads_query_results()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var scope = root.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await settings.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Payment.Mode] = "live" });

        var handler = new StubHandler
        {
            Respond = _ => "{\"APIConnect\":\"DONE\",\"no_of_trans_found\":2,\"element\":[{\"status\":\"FAILED\",\"tran_id\":\"T2\"},{\"status\":\"VALIDATED\",\"tran_id\":\"T2\",\"val_id\":\"V2\",\"bank_tran_id\":\"B2\"}]}"
        };
        var client = new SslCommerzClient(new HttpClient(handler), settings, NullLogger<SslCommerzClient>.Instance);

        var q = await client.QueryByTranIdAsync("T2");

        Assert.True(q.Found);
        Assert.True(q.IsValidStatus);
        Assert.Equal("V2", q.ValId);
        Assert.StartsWith("https://securepay.sslcommerz.com/", handler.Urls[0]);
    }

    [Fact]
    public async Task Gateway_client_init_sends_required_fields_and_reads_the_checkout_url()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var scope = root.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();

        string? body = null;
        var handler = new StubHandler
        {
            Respond = r =>
            {
                body = r.Content!.ReadAsStringAsync().Result;
                return "{\"status\":\"SUCCESS\",\"sessionkey\":\"SK1\",\"GatewayPageURL\":\"https://sandbox.sslcommerz.com/EasyCheckOut/x\"}";
            }
        };
        var client = new SslCommerzClient(new HttpClient(handler), settings, NullLogger<SslCommerzClient>.Instance);

        var init = await client.InitSessionAsync(new GatewayInitRequest(
            "TRAN1", 1234.5m, "BDT", "https://x/s", "https://x/f", "https://x/c", "https://x/i",
            "Product", "Cat", "Name", "a@b.com", "017", "Addr", "Dhaka", "1000", "7", true, 6));

        Assert.True(init.Success);
        Assert.Equal("SK1", init.SessionKey);
        Assert.Contains("total_amount=1234.50", body);
        Assert.Contains("tran_id=TRAN1", body);
        Assert.Contains("emi_option=1", body);
        Assert.Contains("emi_selected_inst=6", body);
        Assert.Contains("store_id=teststore", body);
        Assert.StartsWith("https://sandbox.sslcommerz.com/gwprocess/v4/api.php", handler.Urls[0]);
    }

    // ---- i18n -------------------------------------------------------------------------------------

    [Fact]
    public void Payments_i18n_files_have_identical_keys_and_no_empty_values()
    {
        static Dictionary<string, string> Load(string lang) =>
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "payments.json")))!;

        var en = Load("en");
        var bn = Load("bn");
        Assert.NotEmpty(en);
        Assert.Empty(en.Keys.Except(bn.Keys));
        Assert.Empty(bn.Keys.Except(en.Keys));
        Assert.All(en.Concat(bn), kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
        Assert.All(en.Keys, k => Assert.StartsWith("payments.", k));
    }

    [Fact]
    public void Payments_module_files_contain_no_hardcoded_colors()
    {
        var files = new List<string>();
        foreach (var dir in new[]
        {
            TestPaths.WebProject("Areas", "Admin", "Views", "Payments"), TestPaths.WebProject("Areas", "Admin", "Views", "BankTransfers"),
            TestPaths.WebProject("Areas", "Admin", "Views", "PaymentLedger"), TestPaths.WebProject("Areas", "Admin", "Views", "PaymentSettings"),
            TestPaths.WebProject("Areas", "User", "Views", "Payments"), TestPaths.WebProject("Views", "PaymentResult")
        })
            files.AddRange(Directory.GetFiles(dir, "*.cshtml"));
        files.Add(TestPaths.WebProject("wwwroot", "css", "modules", "payments.css"));

        foreach (var f in files)
            Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b", File.ReadAllText(f));
    }
}
