using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Services.Payments;

namespace BakkahHolding.Tests;

// =====================================================================================================
// T2 test doubles (prefixed T2 so they never collide with other test files in this assembly)
// =====================================================================================================

/// <summary>Scriptable HTTP handler: records every request (method, url, body) and returns a canned response.</summary>
internal sealed class T2HttpHandler : HttpMessageHandler
{
    public sealed record Captured(HttpMethod Method, string Url, string Body);

    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
    public List<Captured> Requests { get; } = new();

    public T2HttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    public static T2HttpHandler Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(_ => new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new Captured(request.Method, request.RequestUri!.AbsoluteUri, body));
        return _respond(request);
    }
}

internal sealed class T2CapturingLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Add(formatter(state, exception) + (exception == null ? "" : " | " + exception));
}

internal sealed class T2Gateway : ISslCommerzGateway
{
    public bool InitSucceeds { get; set; } = true;
    public List<GatewayInitRequest> InitRequests { get; } = new();
    public Dictionary<string, GatewayValidation> Validations { get; } = new();
    public Dictionary<string, GatewayQueryResult> Queries { get; } = new();
    public int ValidateCalls { get; private set; }

    public Task<GatewayInitResult> InitSessionAsync(GatewayInitRequest request, CancellationToken ct = default)
    {
        InitRequests.Add(request);
        return Task.FromResult(InitSucceeds
            ? new GatewayInitResult(true, "SES-" + request.TranId, "https://sandbox.sslcommerz.com/EasyCheckOut/" + request.TranId, null, "{\"status\":\"SUCCESS\"}")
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
        Task.FromResult(new GatewayRefundResult(true, "success", "REF", null, null));

    public static GatewayValidation Valid(string tranId, string valId, decimal amount, string currency = "BDT",
        int? risk = 0, string bankTran = "BANK-A", string status = "VALID") =>
        new(true, status, tranId, valId, amount, currency, bankTran, "VISA", amount, risk, risk == 1 ? "Risky" : "Safe", null, "{\"status\":\"" + status + "\"}");
}

internal sealed class T2SettleHandler : IPaymentSettlementHandler
{
    public T2SettleHandler(PaymentPurposeType purpose, List<PaymentSettlement> log) { Purpose = purpose; Log = log; }
    public PaymentPurposeType Purpose { get; }
    public List<PaymentSettlement> Log { get; }
    public Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default)
    {
        Log.Add(settlement);
        return Task.CompletedTask;
    }
}

// =====================================================================================================
// SslCommerzClient: request building / response parsing with a fake HttpMessageHandler (no network)
// =====================================================================================================

public class T2SslCommerzClientTests
{
    private const string Password = "T2-secret-store-pass";

    private static async Task<IServiceScope> ScopeAsync(BakkahWebFactory root, bool live = false, bool withPassword = true, string storeId = "t2store")
    {
        await root.SeedAsync();
        var scope = root.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await settings.SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Payment.GatewayEnabled] = "true",
            [SettingKeys.Payment.StoreId] = storeId,
            [SettingKeys.Payment.Mode] = live ? "live" : "sandbox",
        });
        await settings.SetSslCommerzStorePasswordAsync(withPassword ? Password : null);
        return scope;
    }

    private static SslCommerzClient Client(IServiceScope scope, T2HttpHandler handler, ILogger<SslCommerzClient>? log = null) =>
        new(new HttpClient(handler), scope.ServiceProvider.GetRequiredService<ISiteSettings>(),
            log ?? new T2CapturingLogger<SslCommerzClient>());

    private static GatewayInitRequest Init(decimal amount = 1500.5m, bool emi = false, int? inst = null, string name = "AC servicing") =>
        new("BKS261203120000ABCD1234", amount, "BDT",
            "https://example.test/payments/sslcommerz/success", "https://example.test/payments/sslcommerz/fail",
            "https://example.test/payments/sslcommerz/cancel", "https://example.test/payments/sslcommerz/ipn",
            name, "Service", "Test User", "user@example.test", "01700000000", "House 1", "Dhaka", "1212", "77", emi, inst);

    private static Dictionary<string, string> Form(string body) =>
        body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0].Replace('+', ' ')), p => Uri.UnescapeDataString((p.Length > 1 ? p[1] : "").Replace('+', ' ')));

    [Fact]
    public async Task Init_posts_form_to_sandbox_with_all_required_params_and_invariant_amount()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);
        var handler = T2HttpHandler.Json("{\"status\":\"SUCCESS\",\"sessionkey\":\"SK1\",\"GatewayPageURL\":\"https://sandbox.sslcommerz.com/EasyCheckOut/SK1\"}");

        var old = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("fr-FR"); // comma decimal separator must not leak into total_amount
        GatewayInitResult result;
        try { result = await Client(scope, handler).InitSessionAsync(Init()); }
        finally { CultureInfo.CurrentCulture = old; }

        Assert.True(result.Success);
        Assert.Equal("SK1", result.SessionKey);
        Assert.Equal("https://sandbox.sslcommerz.com/EasyCheckOut/SK1", result.GatewayPageUrl);

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("https://sandbox.sslcommerz.com/gwprocess/v4/api.php", req.Url);
        var f = Form(req.Body);
        Assert.Equal("t2store", f["store_id"]);
        Assert.Equal(Password, f["store_passwd"]);
        Assert.Equal("1500.50", f["total_amount"]);
        Assert.Equal("BDT", f["currency"]);
        Assert.Equal("BKS261203120000ABCD1234", f["tran_id"]);
        Assert.Equal("77", f["value_a"]);
        Assert.EndsWith("/payments/sslcommerz/success", f["success_url"]);
        Assert.EndsWith("/payments/sslcommerz/fail", f["fail_url"]);
        Assert.EndsWith("/payments/sslcommerz/cancel", f["cancel_url"]);
        Assert.EndsWith("/payments/sslcommerz/ipn", f["ipn_url"]);
        Assert.Equal("general", f["product_profile"]);
        Assert.Equal("Service", f["product_category"]);
        Assert.Equal("Bangladesh", f["cus_country"]);
        foreach (var k in new[] { "cus_name", "cus_email", "cus_phone", "cus_add1", "cus_city", "cus_postcode" })
            Assert.True(f.ContainsKey(k) && f[k].Length > 0, k);
        Assert.False(f.ContainsKey("emi_option"));
    }

    [Fact]
    public async Task Init_uses_live_host_in_live_mode()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root, live: true);
        var handler = T2HttpHandler.Json("{\"status\":\"SUCCESS\",\"sessionkey\":\"S\",\"GatewayPageURL\":\"https://securepay.sslcommerz.com/x\"}");

        await Client(scope, handler).InitSessionAsync(Init());

        Assert.Equal("https://securepay.sslcommerz.com/gwprocess/v4/api.php", handler.Requests[0].Url);
    }

    [Fact]
    public async Task Init_adds_emi_params_only_when_requested_and_truncates_long_fields()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);
        var handler = T2HttpHandler.Json("{\"status\":\"SUCCESS\",\"sessionkey\":\"S\",\"GatewayPageURL\":\"https://sandbox.sslcommerz.com/x\"}");

        await Client(scope, handler).InitSessionAsync(Init(emi: true, inst: 6, name: new string('x', 400)));

        var f = Form(handler.Requests[0].Body);
        Assert.Equal("1", f["emi_option"]);
        Assert.Equal("6", f["emi_max_inst_option"]);
        Assert.Equal("6", f["emi_selected_inst"]);
        Assert.Equal(255, f["product_name"].Length);
    }

    [Fact]
    public async Task Init_rejection_and_transport_failures_return_failure_without_throwing()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);

        var rejected = await Client(scope, T2HttpHandler.Json("{\"status\":\"FAILED\",\"failedreason\":\"Invalid Store\"}")).InitSessionAsync(Init());
        Assert.False(rejected.Success);
        Assert.Equal("Invalid Store", rejected.Error);

        var http500 = await Client(scope, T2HttpHandler.Json("oops", HttpStatusCode.InternalServerError)).InitSessionAsync(Init());
        Assert.False(http500.Success);
        Assert.Contains("500", http500.Error);

        var notJson = await Client(scope, T2HttpHandler.Json("<html>nope</html>")).InitSessionAsync(Init());
        Assert.False(notJson.Success);

        var down = await Client(scope, new T2HttpHandler(_ => throw new HttpRequestException("boom"))).InitSessionAsync(Init());
        Assert.False(down.Success);
        Assert.Equal("Could not reach the payment gateway", down.Error);
    }

    [Fact]
    public async Task Missing_credentials_never_hit_the_network()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root, withPassword: false);
        var handler = T2HttpHandler.Json("{}");
        var client = Client(scope, handler);

        Assert.False((await client.InitSessionAsync(Init())).Success);
        Assert.False((await client.ValidateAsync("V1")).Reachable);
        Assert.False((await client.QueryByTranIdAsync("T1")).Reachable);
        Assert.False((await client.RefundAsync("B1", 10m, "r", "ref")).Reachable);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Validate_builds_query_url_and_parses_all_fields()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);
        var handler = T2HttpHandler.Json(
            "{\"status\":\"VALID\",\"tran_id\":\"TR1\",\"val_id\":\"V 1\",\"amount\":\"1500.50\",\"currency\":\"BDT\"," +
            "\"bank_tran_id\":\"BK1\",\"card_type\":\"VISA-Dutch Bangla\",\"store_amount\":\"1463.00\",\"risk_level\":\"0\",\"risk_title\":\"Safe\"}");

        var v = await Client(scope, handler).ValidateAsync("V 1");

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.StartsWith("https://sandbox.sslcommerz.com/validator/api/validationserverAPI.php?", req.Url);
        Assert.Contains("val_id=V%201", req.Url);
        Assert.Contains("store_id=t2store", req.Url);
        Assert.Contains("format=json", req.Url);

        Assert.True(v.Reachable);
        Assert.True(v.IsValidStatus);
        Assert.Equal("TR1", v.TranId);
        Assert.Equal(1500.50m, v.Amount);
        Assert.Equal("BDT", v.Currency);
        Assert.Equal("BK1", v.BankTranId);
        Assert.Equal(1463.00m, v.StoreAmount);
        Assert.Equal(0, v.RiskLevel);
    }

    [Fact]
    public async Task Validate_reports_original_currency_when_customer_paid_in_another_currency()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);
        var handler = T2HttpHandler.Json(
            "{\"status\":\"VALIDATED\",\"tran_id\":\"TR1\",\"val_id\":\"V1\",\"amount\":\"12000.00\",\"currency\":\"BDT\",\"currency_type\":\"USD\",\"currency_amount\":\"100.00\",\"risk_level\":1}");

        var v = await Client(scope, handler).ValidateAsync("V1");

        Assert.True(v.IsValidStatus);
        Assert.Equal("USD", v.Currency);
        Assert.Equal(100.00m, v.Amount);
        Assert.Equal(1, v.RiskLevel); // numeric json risk_level is parsed too
    }

    [Fact]
    public async Task Validate_unreachable_on_http_error_and_invalid_status_is_not_valid()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);

        var err = await Client(scope, T2HttpHandler.Json("x", HttpStatusCode.BadGateway)).ValidateAsync("V1");
        Assert.False(err.Reachable);
        Assert.False(err.IsValidStatus);

        var invalid = await Client(scope, T2HttpHandler.Json("{\"status\":\"INVALID_TRANSACTION\"}")).ValidateAsync("V1");
        Assert.True(invalid.Reachable);
        Assert.False(invalid.IsValidStatus);

        var pending = await Client(scope, T2HttpHandler.Json("{\"status\":\"PENDING\"}")).ValidateAsync("V1");
        Assert.False(pending.IsValidStatus);
    }

    [Fact]
    public async Task Query_prefers_valid_element_and_handles_empty_and_failed_api()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);

        var handler = T2HttpHandler.Json(
            "{\"APIConnect\":\"DONE\",\"no_of_trans_found\":2,\"element\":[{\"status\":\"FAILED\",\"tran_id\":\"TR1\"},{\"status\":\"VALID\",\"tran_id\":\"TR1\",\"val_id\":\"V9\",\"bank_tran_id\":\"BK9\"}]}");
        var q = await Client(scope, handler).QueryByTranIdAsync("TR1");
        Assert.Contains("tran_id=TR1", handler.Requests[0].Url);
        Assert.Contains("merchantTransIDvalidationAPI.php", handler.Requests[0].Url);
        Assert.True(q.Found);
        Assert.True(q.IsValidStatus);
        Assert.Equal("V9", q.ValId);
        Assert.Equal("BK9", q.BankTranId);

        var failedOnly = await Client(scope, T2HttpHandler.Json("{\"APIConnect\":\"DONE\",\"element\":[{\"status\":\"CANCELLED\"}]}")).QueryByTranIdAsync("TR1");
        Assert.True(failedOnly.IsFailedStatus);
        Assert.False(failedOnly.IsValidStatus);

        var none = await Client(scope, T2HttpHandler.Json("{\"APIConnect\":\"DONE\",\"element\":[]}")).QueryByTranIdAsync("TR1");
        Assert.True(none.Reachable);
        Assert.False(none.Found);

        var bad = await Client(scope, T2HttpHandler.Json("{\"APIConnect\":\"INVALID_REQUEST\"}")).QueryByTranIdAsync("TR1");
        Assert.False(bad.Reachable);

        var bySession = T2HttpHandler.Json("{\"APIConnect\":\"DONE\",\"element\":[]}");
        await Client(scope, bySession).QueryBySessionAsync("SK 1");
        Assert.Contains("sessionkey=SK%201", bySession.Requests[0].Url);
    }

    [Fact]
    public async Task Refund_parses_status_and_forces_failed_when_api_not_done()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);

        var ok = await Client(scope, T2HttpHandler.Json("{\"APIConnect\":\"DONE\",\"status\":\"success\",\"refund_ref_id\":\"RR1\"}")).RefundAsync("BK1", 10m, "reason", "RF1");
        Assert.Equal("success", ok.Status);
        Assert.Equal("RR1", ok.RefundRef);

        var h = T2HttpHandler.Json("{\"APIConnect\":\"INVALID\",\"status\":\"success\"}");
        var forced = await Client(scope, h).RefundAsync("BK1", 10.5m, "reason", "RF1");
        Assert.Equal("failed", forced.Status);
        Assert.Contains("refund_amount=10.50", h.Requests[0].Url);
    }

    [Fact]
    public async Task Password_is_redacted_from_raw_responses_and_never_logged()
    {
        using var root = new BakkahWebFactory();
        using var scope = await ScopeAsync(root);
        var log = new T2CapturingLogger<SslCommerzClient>();

        // gateway echoes the password back in the payload
        var echo = T2HttpHandler.Json("{\"status\":\"VALID\",\"tran_id\":\"T\",\"debug\":\"" + Password + "\"}");
        var v = await Client(scope, echo, log).ValidateAsync("V1");
        Assert.DoesNotContain(Password, v.RawJson);

        // transport errors whose message carries the URL (with password) must not reach the log
        var leaky = new T2HttpHandler(r => throw new HttpRequestException("failed " + r.RequestUri));
        await Client(scope, leaky, log).ValidateAsync("V1");
        await Client(scope, T2HttpHandler.Json("garbage", HttpStatusCode.OK), log).ValidateAsync("V1");
        await Client(scope, T2HttpHandler.Json("x", HttpStatusCode.InternalServerError), log).ValidateAsync("V1");

        Assert.NotEmpty(log.Lines);
        Assert.All(log.Lines, l => Assert.DoesNotContain(Password, l));
        Assert.All(log.Lines, l => Assert.DoesNotContain("store_passwd", l));
    }
}

// =====================================================================================================
// PaymentService.ConfirmPayment and friends (real service + EF InMemory + scripted gateway)
// =====================================================================================================

public class T2PaymentConfirmTests
{
    private sealed record Env(WebApplicationFactory<Program> Factory, T2Gateway Gateway, List<PaymentSettlement> Settled);

    private static async Task<Env> CreateAsync(BakkahWebFactory root)
    {
        await root.SeedAsync();
        var gateway = new T2Gateway();
        var settled = new List<PaymentSettlement>();
        var factory = root.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<ISslCommerzGateway>();
            s.AddSingleton<ISslCommerzGateway>(gateway);
            s.RemoveAll<IPaymentSettlementHandler>();
            s.AddSingleton<IPaymentSettlementHandler>(new T2SettleHandler(PaymentPurposeType.Service, settled));
        }));
        using (var scope = factory.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
            await settings.SaveAsync(new Dictionary<string, string?>
            {
                [SettingKeys.Payment.GatewayEnabled] = "true",
                [SettingKeys.Payment.StoreId] = "t2store",
                [SettingKeys.Payment.MaxGatewayAmount] = "500000",
                [SettingKeys.Payment.MinGatewayAmount] = "10",
            });
            await settings.SetSslCommerzStorePasswordAsync("T2-store-password");
        }
        return new Env(factory, gateway, settled);
    }

    private static CreatePaymentRequest Req(decimal amount = 2500m, int refId = 5) =>
        new(PaymentPurposeType.Service, refId, amount, "BDT", "user-t2", "T2 User", "t2@example.test", "01700000000", "Plumbing");

    private static GatewayCallback Cb(string source, string tranId, string valId) =>
        new(source, tranId, valId, "VALID", null, null, null, "{\"x\":1}");

    private static async Task<List<PaymentLedgerEntry>> LedgerAsync(IServiceScope scope, int paymentId) =>
        (await scope.ServiceProvider.GetRequiredService<IPaymentLedgerService>().ForPaymentAsync(paymentId)).ToList();

    [Fact]
    public async Task Duplicate_ipn_and_success_redirect_settle_once_with_one_paid_ledger_credit()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500m);

        var ipn = await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));
        var redirect = await payments.ConfirmPaymentAsync(s.TranId, Cb("success", s.TranId, "V1"));
        var ipnAgain = await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        Assert.True(ipn.Success);
        Assert.False(ipn.AlreadyProcessed);
        Assert.True(redirect.Success);
        Assert.True(redirect.AlreadyProcessed);
        Assert.True(ipnAgain.AlreadyProcessed);
        Assert.Single(env.Settled);
        Assert.Equal(s.PaymentId, env.Settled[0].PaymentId);
        Assert.Equal(2500m, env.Settled[0].Amount);

        var ledger = await LedgerAsync(scope, s.PaymentId);
        Assert.Single(ledger, e => e.EntryType == LedgerEntryType.Paid);
        Assert.Equal(1, env.Gateway.ValidateCalls); // later calls short-circuit, no extra validation
    }

    [Fact]
    public async Task Ledger_is_balanced_for_a_paid_payment_and_ids_only_grow()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(1234.50m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 1234.50m);
        await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        var ledger = await LedgerAsync(scope, s.PaymentId);
        var credits = ledger.Where(e => e.Direction == LedgerDirection.Credit).Sum(e => e.Amount);
        var debits = ledger.Where(e => e.Direction == LedgerDirection.Debit).Sum(e => e.Amount);

        Assert.Equal(1234.50m, credits - debits);
        Assert.All(ledger, e => { Assert.Equal("BDT", e.Currency); Assert.Equal(s.TranId, e.TranId); Assert.True(e.Amount >= 0m); });
        Assert.Equal(ledger.Select(e => e.Id).OrderBy(i => i), ledger.Select(e => e.Id)); // chronological
        Assert.Equal(LedgerEntryType.Initiated, ledger[0].EntryType);
    }

    [Fact]
    public async Task Ledger_entries_cannot_be_updated_or_deleted()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var s = await payments.CreateSessionAsync(Req());

        var entry = await db.PaymentLedgerEntries.FirstAsync(e => e.PaymentId == s.PaymentId);
        entry.Amount = 1m;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        var again = await db.PaymentLedgerEntries.FirstAsync(e => e.PaymentId == s.PaymentId);
        db.PaymentLedgerEntries.Remove(again);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        Assert.NotEqual(1m, (await db.PaymentLedgerEntries.AsNoTracking().FirstAsync(e => e.PaymentId == s.PaymentId)).Amount);
    }

    [Fact]
    public async Task Ledger_append_always_inserts_a_new_row()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var ledgerSvc = scope.ServiceProvider.GetRequiredService<IPaymentLedgerService>();
        var s = await payments.CreateSessionAsync(Req());
        var before = (await ledgerSvc.ForPaymentAsync(s.PaymentId)).Count;
        var existingId = (await ledgerSvc.ForPaymentAsync(s.PaymentId))[0].Id;

        await ledgerSvc.AppendAsync(new PaymentLedgerEntry
        {
            Id = existingId, // an attempt to overwrite must be ignored: a new row is inserted instead
            PaymentId = s.PaymentId, TranId = s.TranId, EntryType = LedgerEntryType.Adjustment, Amount = 0m, Note = "t2"
        });

        var after = await ledgerSvc.ForPaymentAsync(s.PaymentId);
        Assert.Equal(before + 1, after.Count);
        Assert.Equal(LedgerEntryType.Initiated, after[0].EntryType);
    }

    [Fact]
    public async Task Amount_mismatch_goes_to_review_and_is_never_settled()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 100m); // customer paid less than asked

        var r = await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        Assert.False(r.Success);
        Assert.Equal(PaymentStatus.Review, r.Status);
        Assert.Empty(env.Settled);
        var stored = await payments.GetAsync(s.PaymentId);
        Assert.Equal(PaymentStatus.Review, stored!.Status);
        Assert.Null(stored.PaidAt);
        var ledger = await LedgerAsync(scope, s.PaymentId);
        Assert.Contains(ledger, e => e.EntryType == LedgerEntryType.ReviewFlagged);
        Assert.DoesNotContain(ledger, e => e.EntryType == LedgerEntryType.Paid);

        // a later redirect cannot push a Review payment to Paid
        var again = await payments.ConfirmPaymentAsync(s.TranId, Cb("success", s.TranId, "V1"));
        Assert.False(again.Success);
        Assert.Empty(env.Settled);
    }

    [Fact]
    public async Task Overpayment_is_also_flagged_not_accepted()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500.01m);

        var r = await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        Assert.Equal(PaymentStatus.Review, r.Status);
        Assert.Empty(env.Settled);
    }

    [Fact]
    public async Task Currency_mismatch_goes_to_review()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500m, currency: "USD");

        var r = await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        Assert.False(r.Success);
        Assert.Equal(PaymentStatus.Review, r.Status);
        Assert.Empty(env.Settled);
    }

    [Fact]
    public async Task Unknown_or_blank_tran_id_is_rejected_without_calling_the_gateway()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        env.Gateway.Validations["V1"] = T2Gateway.Valid("NOPE", "V1", 100m);

        var unknown = await payments.ConfirmPaymentAsync("NOPE", Cb("ipn", "NOPE", "V1"));
        var blank = await payments.ConfirmPaymentAsync("  ", null);
        var failed = await payments.MarkNotCompletedAsync("NOPE", PaymentStatus.Failed, "x");

        Assert.False(unknown.Success);
        Assert.False(blank.Success);
        Assert.False(failed.Success);
        Assert.Equal(0, env.Gateway.ValidateCalls);
        Assert.Empty(env.Settled);
        Assert.Empty(await db.Payments.ToListAsync());
    }

    [Fact]
    public async Task Forged_callback_status_is_ignored_when_gateway_does_not_confirm()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));

        // attacker posts status=VALID, amount, currency and a made-up val_id; the gateway has never heard of it
        var forged = new GatewayCallback("ipn", s.TranId, "FORGED", "VALID", "2500.00", "BDT", "BANKX", "{\"status\":\"VALID\"}");
        var r = await payments.ConfirmPaymentAsync(s.TranId, forged);

        Assert.False(r.Success);
        Assert.Equal(PaymentStatus.Pending, r.Status);
        Assert.Empty(env.Settled);
        Assert.Equal(1, env.Gateway.ValidateCalls);
    }

    [Theory]
    [InlineData("INVALID_TRANSACTION")]
    [InlineData("FAILED")]
    [InlineData("PENDING")]
    [InlineData("CANCELLED")]
    public async Task Non_valid_gateway_status_never_marks_paid(string gatewayStatus)
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500m, status: gatewayStatus);

        var r = await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        Assert.False(r.Success);
        Assert.Equal(PaymentStatus.Pending, (await payments.GetAsync(s.PaymentId))!.Status);
        Assert.Empty(env.Settled);
        Assert.DoesNotContain(await LedgerAsync(scope, s.PaymentId), e => e.EntryType == LedgerEntryType.Paid);
    }

    [Fact]
    public async Task Validation_of_another_transaction_is_ignored()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var a = await payments.CreateSessionAsync(Req(2500m, 1));
        var b = await payments.CreateSessionAsync(Req(2500m, 2));
        env.Gateway.Validations["VA"] = T2Gateway.Valid(a.TranId, "VA", 2500m);

        // replay A's val_id against B's tran_id
        var r = await payments.ConfirmPaymentAsync(b.TranId, Cb("success", b.TranId, "VA"));

        Assert.False(r.Success);
        Assert.Equal(PaymentStatus.Pending, (await payments.GetAsync(b.PaymentId))!.Status);
        Assert.Empty(env.Settled);
    }

    [Fact]
    public async Task Risk_level_one_goes_to_review_then_admin_can_approve_exactly_once()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var admin = scope.ServiceProvider.GetRequiredService<IPaymentAdminService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500m, risk: 1);

        var r = await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        Assert.False(r.Success);
        Assert.Equal(PaymentStatus.Review, r.Status);
        Assert.Empty(env.Settled);
        Assert.Equal(1, (await payments.GetAsync(s.PaymentId))!.RiskLevel);

        var approved = await admin.ApproveReviewAsync(s.PaymentId, "admin-1", "looks fine");
        Assert.True(approved.Success);
        Assert.Equal(PaymentStatus.Paid, approved.Status);
        Assert.Single(env.Settled);

        // second approval is refused (no longer in review) and nothing is settled twice
        await Assert.ThrowsAsync<PaymentValidationException>(() => admin.ApproveReviewAsync(s.PaymentId, "admin-1", null));
        Assert.Single(env.Settled);

        var ledger = await LedgerAsync(scope, s.PaymentId);
        Assert.Single(ledger, e => e.EntryType == LedgerEntryType.ManualConfirmed && e.ActorUserId == "admin-1");
        Assert.Equal(2500m, ledger.Where(e => e.Direction == LedgerDirection.Credit).Sum(e => e.Amount));
    }

    [Fact]
    public async Task Risk_level_one_can_be_rejected_by_admin()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var admin = scope.ServiceProvider.GetRequiredService<IPaymentAdminService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500m, risk: 1);
        await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        var rejected = await admin.RejectReviewAsync(s.PaymentId, "admin-1", "fraud");

        Assert.Equal(PaymentStatus.Failed, rejected.Status);
        Assert.Empty(env.Settled);
        Assert.Equal(PaymentStatus.Failed, (await payments.GetAsync(s.PaymentId))!.Status);
    }

    [Fact]
    public async Task Unique_val_id_and_bank_tran_id_guard_sends_reuse_to_review()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var a = await payments.CreateSessionAsync(Req(2500m, 1));
        var b = await payments.CreateSessionAsync(Req(2500m, 2));
        var c = await payments.CreateSessionAsync(Req(2500m, 3));

        env.Gateway.Validations["V1"] = T2Gateway.Valid(a.TranId, "V1", 2500m, bankTran: "BANK-1");
        Assert.True((await payments.ConfirmPaymentAsync(a.TranId, Cb("ipn", a.TranId, "V1"))).Success);

        // B: same val_id, gateway (or an attacker's replay) claims it belongs to B
        env.Gateway.Validations["V1"] = T2Gateway.Valid(b.TranId, "V1", 2500m, bankTran: "BANK-2");
        var rb = await payments.ConfirmPaymentAsync(b.TranId, Cb("ipn", b.TranId, "V1"));
        Assert.Equal(PaymentStatus.Review, rb.Status);

        // C: fresh val_id but reused bank_tran_id
        env.Gateway.Validations["V3"] = T2Gateway.Valid(c.TranId, "V3", 2500m, bankTran: "BANK-1");
        var rc = await payments.ConfirmPaymentAsync(c.TranId, Cb("ipn", c.TranId, "V3"));
        Assert.Equal(PaymentStatus.Review, rc.Status);

        Assert.Single(env.Settled);
        Assert.Equal(a.PaymentId, env.Settled[0].PaymentId);
    }

    [Fact]
    public async Task Missing_val_id_falls_back_to_transaction_query_and_settles_when_valid()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Queries[s.TranId] = new GatewayQueryResult(true, true, "VALID", s.TranId, "VQ", "BANKQ", null, "{}");
        env.Gateway.Validations["VQ"] = T2Gateway.Valid(s.TranId, "VQ", 2500m, bankTran: "BANKQ");

        var r = await payments.ConfirmPaymentAsync(s.TranId, new GatewayCallback("success", s.TranId, null, null, null, null, null, null));

        Assert.True(r.Success);
        Assert.Single(env.Settled);
    }

    [Fact]
    public async Task Failed_and_cancel_returns_never_downgrade_a_paid_payment()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500m);
        await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        var late = await payments.MarkNotCompletedAsync(s.TranId, PaymentStatus.Cancelled, "user cancelled");

        Assert.True(late.AlreadyProcessed);
        Assert.Equal(PaymentStatus.Paid, (await payments.GetAsync(s.PaymentId))!.Status);
    }

    [Fact]
    public async Task Cap_boundaries_are_enforced_server_side_for_every_purpose()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var over = await payments.CreateSessionAsync(Req(500000.01m));
        var way = await payments.CreateSessionAsync(Req(5_000_000m));
        var atCap = await payments.CreateSessionAsync(Req(500000m));
        var negative = await payments.CreateSessionAsync(Req(-50m));
        var tiny = await payments.CreateSessionAsync(Req(9.99m));

        Assert.False(over.Success);
        Assert.True(over.ExceedsGatewayCap);
        Assert.False(way.Success);
        Assert.True(way.ExceedsGatewayCap);
        Assert.True(atCap.Success);
        Assert.False(negative.Success);
        Assert.False(tiny.Success);
        Assert.Single(env.Gateway.InitRequests); // only the at-cap request reached the gateway
        Assert.Equal("500000.00", env.Gateway.InitRequests[0].Amount.ToString("0.00", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Invalid_currency_codes_are_rejected()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        foreach (var cur in new[] { "", "BD", "BDTX", "B1T", "৳" })
        {
            var r = await payments.CreateSessionAsync(Req() with { Currency = cur });
            Assert.False(r.Success);
        }
        Assert.Empty(env.Gateway.InitRequests);
    }

    [Fact]
    public async Task Gateway_init_never_receives_credentials_and_stored_payloads_contain_no_secret()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var s = await payments.CreateSessionAsync(Req());
        env.Gateway.Validations["V1"] = T2Gateway.Valid(s.TranId, "V1", 2500m);
        await payments.ConfirmPaymentAsync(s.TranId, Cb("ipn", s.TranId, "V1"));

        // credentials are resolved inside the gateway client, so the typed request cannot carry them
        Assert.Empty(typeof(GatewayInitRequest).GetProperties().Where(p => p.Name.Contains("Passw", StringComparison.OrdinalIgnoreCase)));

        const string secret = "T2-store-password";
        var payment = await db.Payments.AsNoTracking().SingleAsync();
        var blob = JsonSerializer.Serialize(payment) + JsonSerializer.Serialize(await db.PaymentLedgerEntries.AsNoTracking().ToListAsync());
        Assert.DoesNotContain(secret, blob);
    }

    [Fact]
    public async Task Reconciliation_settles_pending_payments_paid_at_the_gateway_and_stays_idempotent()
    {
        using var root = new BakkahWebFactory();
        var env = await CreateAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var s = await payments.CreateSessionAsync(Req(2500m));
        var p = await db.Payments.SingleAsync();
        p.CreatedAt = DateTime.UtcNow.AddMinutes(-10);
        await db.SaveChangesAsync();
        env.Gateway.Queries[s.TranId] = new GatewayQueryResult(true, true, "VALID", s.TranId, "VR", "BANKR", null, "{}");
        env.Gateway.Validations["VR"] = T2Gateway.Valid(s.TranId, "VR", 2500m, bankTran: "BANKR");

        var changed = await payments.ReconcilePendingAsync();
        var changedAgain = await payments.ReconcilePendingAsync();

        Assert.Equal(1, changed);
        Assert.Equal(0, changedAgain);
        Assert.Single(env.Settled);
    }
}

// =====================================================================================================
// Secrets: encrypted password round trip, never returned to the client
// =====================================================================================================

public class T2PaymentSecretsTests
{
    private const string Secret = "T2-round-trip-Secret!";

    [Fact]
    public async Task Password_is_encrypted_at_rest_and_round_trips()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var scope = root.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await settings.SetSslCommerzStorePasswordAsync(Secret);

        Assert.Equal(Secret, await settings.GetSslCommerzStorePasswordAsync());
        var row = await db.Settings.AsNoTracking().SingleAsync(x => x.Key == SettingKeys.Payment.StorePasswordEncrypted);
        Assert.False(string.IsNullOrEmpty(row.Value));
        Assert.DoesNotContain(Secret, row.Value);
        Assert.NotEqual(Secret, row.Value);

        // clearing removes it
        await settings.SetSslCommerzStorePasswordAsync("");
        Assert.True(string.IsNullOrEmpty(await settings.GetSslCommerzStorePasswordAsync()));
        Assert.False((await settings.GetAsync()).Payment.HasStorePassword);
    }

    [Fact]
    public async Task Protector_round_trips_and_rejects_tampered_or_empty_values()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var protector = root.Services.GetRequiredService<ISecretProtector>();

        var enc = protector.Protect(Secret);
        Assert.NotEqual(Secret, enc);
        Assert.DoesNotContain(Secret, enc);
        Assert.Equal(Secret, protector.Unprotect(enc));
        Assert.NotEqual(enc, protector.Protect(Secret)); // randomised, not a deterministic hash

        Assert.Null(protector.Unprotect(enc + "tampered"));
        Assert.Null(protector.Unprotect("not-a-protected-payload"));
        Assert.Null(protector.Unprotect(null));
        Assert.Null(protector.Unprotect(""));
    }

    [Fact]
    public async Task Password_never_appears_in_settings_model_group_reads_or_json()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var scope = root.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await settings.SetSslCommerzStorePasswordAsync(Secret);

        var model = await settings.GetAsync();
        Assert.True(model.Payment.HasStorePassword);
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(model));
        Assert.DoesNotContain(Secret, model.Payment.ToString());
        Assert.DoesNotContain(typeof(PaymentSettings).GetProperties(), p => p.Name.Contains("Password", StringComparison.OrdinalIgnoreCase) && p.PropertyType == typeof(string));

        var group = await settings.GetGroupAsync(SettingKeys.Groups.Payment);
        Assert.Equal("", group.GetValueOrDefault(SettingKeys.Payment.StorePasswordEncrypted, ""));
        Assert.DoesNotContain(group.Values, v => v.Contains(Secret));
    }

    [Fact]
    public async Task Save_ignores_attempts_to_write_the_password_key_directly()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var scope = root.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await settings.SetSslCommerzStorePasswordAsync(Secret);

        await settings.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Payment.StorePasswordEncrypted] = "plain-text-injected" });

        Assert.Equal(Secret, await settings.GetSslCommerzStorePasswordAsync());
    }
}
