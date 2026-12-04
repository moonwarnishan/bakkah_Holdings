using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Services.Payments;

/// <summary>
/// Thin typed HttpClient over SSLCommerz (no vendor SDK): hosted checkout init, validation API, transaction query
/// and refund. Store id, mode and the (Data Protection encrypted) store password come from admin settings on every
/// call. The password is only ever sent to the gateway; it is never logged, returned or stored in a payload
/// (this client is registered with the default HttpClient request logging removed because some gateway endpoints
/// take credentials in the query string).
/// </summary>
public sealed class SslCommerzClient : ISslCommerzGateway
{
    private const int MaxResponseChars = 1_000_000;

    private readonly HttpClient _http;
    private readonly ISiteSettings _settings;
    private readonly ILogger<SslCommerzClient> _log;

    public SslCommerzClient(HttpClient http, ISiteSettings settings, ILogger<SslCommerzClient> log)
    {
        _http = http;
        _settings = settings;
        _log = log;
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private sealed record Creds(string Host, string StoreId, string Password);

    private async Task<Creds?> GetCredsAsync(CancellationToken ct)
    {
        var ps = (await _settings.GetAsync(ct)).Payment;
        var password = await _settings.GetSslCommerzStorePasswordAsync(ct);
        if (string.IsNullOrWhiteSpace(ps.StoreId) || string.IsNullOrWhiteSpace(password)) return null;
        return new Creds(ps.IsLive ? "securepay.sslcommerz.com" : "sandbox.sslcommerz.com", ps.StoreId.Trim(), password);
    }

    // ------------------------------------------------------------------------------------------------

    public async Task<GatewayInitResult> InitSessionAsync(GatewayInitRequest r, CancellationToken ct = default)
    {
        var c = await GetCredsAsync(ct);
        if (c == null) return new GatewayInitResult(false, null, null, "Gateway credentials are not configured", null);

        var form = new Dictionary<string, string>
        {
            ["store_id"] = c.StoreId,
            ["store_passwd"] = c.Password,
            ["total_amount"] = r.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            ["currency"] = r.Currency,
            ["tran_id"] = r.TranId,
            ["success_url"] = r.SuccessUrl,
            ["fail_url"] = r.FailUrl,
            ["cancel_url"] = r.CancelUrl,
            ["ipn_url"] = r.IpnUrl,
            ["shipping_method"] = "NO",
            ["product_name"] = Cut(r.ProductName, 255),
            ["product_category"] = Cut(r.ProductCategory, 100),
            ["product_profile"] = "general",
            ["cus_name"] = Cut(r.CustomerName, 50),
            ["cus_email"] = Cut(r.CustomerEmail, 50),
            ["cus_add1"] = Cut(r.CustomerAddress, 50),
            ["cus_city"] = Cut(r.CustomerCity, 50),
            ["cus_postcode"] = Cut(r.CustomerPostcode, 30),
            ["cus_country"] = "Bangladesh",
            ["cus_phone"] = Cut(r.CustomerPhone, 20),
            ["value_a"] = r.ReferenceValue
        };
        if (r.UseEmi)
        {
            form["emi_option"] = "1";
            if (r.EmiInstallments is > 0)
            {
                var n = r.EmiInstallments.Value.ToString(CultureInfo.InvariantCulture);
                form["emi_max_inst_option"] = n;
                form["emi_selected_inst"] = n;
            }
        }

        var raw = await SendAsync(HttpMethod.Post, $"https://{c.Host}/gwprocess/v4/api.php", c, new FormUrlEncodedContent(form), ct);
        if (raw.Error != null) return new GatewayInitResult(false, null, null, raw.Error, null);

        var root = raw.Json!.Value;
        var status = Str(root, "status");
        if (!string.Equals(status, "SUCCESS", StringComparison.OrdinalIgnoreCase))
            return new GatewayInitResult(false, null, null, Str(root, "failedreason") ?? "Gateway rejected the session", raw.Text);

        return new GatewayInitResult(true, Str(root, "sessionkey"), Str(root, "GatewayPageURL"), null, raw.Text);
    }

    public async Task<GatewayValidation> ValidateAsync(string valId, CancellationToken ct = default)
    {
        var c = await GetCredsAsync(ct);
        if (c == null) return Unreachable("Gateway credentials are not configured");

        var url = $"https://{c.Host}/validator/api/validationserverAPI.php?val_id={Uri.EscapeDataString(valId)}" +
                  $"&store_id={Uri.EscapeDataString(c.StoreId)}&store_passwd={Uri.EscapeDataString(c.Password)}&format=json";
        var raw = await SendAsync(HttpMethod.Get, url, c, null, ct);
        if (raw.Error != null) return Unreachable(raw.Error);

        var j = raw.Json!.Value;
        // Original transaction currency/amount: when the customer paid in another currency the gateway reports the
        // original in currency_type / currency_amount and the settled BDT value in amount.
        var currencyType = Str(j, "currency_type");
        var currency = !string.IsNullOrWhiteSpace(currencyType) ? currencyType : Str(j, "currency");
        var amount = !string.IsNullOrWhiteSpace(currencyType) && Dec(j, "currency_amount") is { } ca ? ca : Dec(j, "amount");

        return new GatewayValidation(
            Reachable: true, Status: Str(j, "status"), TranId: Str(j, "tran_id"), ValId: Str(j, "val_id"),
            Amount: amount, Currency: currency, BankTranId: Str(j, "bank_tran_id"), CardType: Str(j, "card_type"),
            StoreAmount: Dec(j, "store_amount"), RiskLevel: Int(j, "risk_level"), RiskTitle: Str(j, "risk_title"),
            Error: null, RawJson: raw.Text);
    }

    public Task<GatewayQueryResult> QueryByTranIdAsync(string tranId, CancellationToken ct = default) =>
        QueryAsync("tran_id", tranId, ct);

    public Task<GatewayQueryResult> QueryBySessionAsync(string sessionKey, CancellationToken ct = default) =>
        QueryAsync("sessionkey", sessionKey, ct);

    private async Task<GatewayQueryResult> QueryAsync(string param, string value, CancellationToken ct)
    {
        var c = await GetCredsAsync(ct);
        if (c == null) return new GatewayQueryResult(false, false, null, null, null, null, "Gateway credentials are not configured", null);

        var url = $"https://{c.Host}/validator/api/merchantTransIDvalidationAPI.php?{param}={Uri.EscapeDataString(value)}" +
                  $"&store_id={Uri.EscapeDataString(c.StoreId)}&store_passwd={Uri.EscapeDataString(c.Password)}&format=json";
        var raw = await SendAsync(HttpMethod.Get, url, c, null, ct);
        if (raw.Error != null) return new GatewayQueryResult(false, false, null, null, null, null, raw.Error, null);

        var j = raw.Json!.Value;
        var apiConnect = Str(j, "APIConnect");
        if (!string.Equals(apiConnect, "DONE", StringComparison.OrdinalIgnoreCase))
            return new GatewayQueryResult(false, false, null, null, null, null, "Gateway query failed (" + apiConnect + ")", raw.Text);

        JsonElement? chosen = null;
        if (j.TryGetProperty("element", out var elements) && elements.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in elements.EnumerateArray())
            {
                var st = Str(e, "status");
                if (string.Equals(st, "VALID", StringComparison.OrdinalIgnoreCase) || string.Equals(st, "VALIDATED", StringComparison.OrdinalIgnoreCase))
                {
                    chosen = e;
                    break;
                }
                chosen = e; // otherwise keep the latest element
            }
        }
        if (chosen == null) return new GatewayQueryResult(true, false, null, null, null, null, null, raw.Text);

        var el = chosen.Value;
        return new GatewayQueryResult(true, true, Str(el, "status"), Str(el, "tran_id") ?? value, Str(el, "val_id"),
            Str(el, "bank_tran_id"), null, raw.Text);
    }

    public async Task<GatewayRefundResult> RefundAsync(string bankTranId, decimal amount, string remarks, string referenceId, CancellationToken ct = default)
    {
        var c = await GetCredsAsync(ct);
        if (c == null) return new GatewayRefundResult(false, "failed", null, "Gateway credentials are not configured", null);

        var url = $"https://{c.Host}/validator/api/merchantTransIDvalidationAPI.php?bank_tran_id={Uri.EscapeDataString(bankTranId)}" +
                  $"&refund_amount={amount.ToString("0.00", CultureInfo.InvariantCulture)}" +
                  $"&refund_remarks={Uri.EscapeDataString(Cut(remarks, 255))}&refe_id={Uri.EscapeDataString(Cut(referenceId, 50))}" +
                  $"&store_id={Uri.EscapeDataString(c.StoreId)}&store_passwd={Uri.EscapeDataString(c.Password)}&v=1&format=json";
        var raw = await SendAsync(HttpMethod.Get, url, c, null, ct);
        if (raw.Error != null) return new GatewayRefundResult(false, "failed", null, raw.Error, null);

        var j = raw.Json!.Value;
        var status = (Str(j, "status") ?? "failed").ToLowerInvariant();
        if (!string.Equals(Str(j, "APIConnect"), "DONE", StringComparison.OrdinalIgnoreCase)) status = "failed";
        return new GatewayRefundResult(true, status, Str(j, "refund_ref_id"),
            status == "failed" ? Str(j, "errorReason") ?? "Refund rejected" : null, raw.Text);
    }

    // ------------------------------------------------------------------------------------------------

    private sealed record RawResponse(string? Text, JsonElement? Json, string? Error);

    private async Task<RawResponse> SendAsync(HttpMethod method, string url, Creds c, HttpContent? content, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url) { Content = content };
            using var response = await _http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            if (text.Length > MaxResponseChars) text = text[..MaxResponseChars];
            text = Redact(text, c.Password);

            if (!response.IsSuccessStatusCode)
            {
                _log.LogWarning("SSLCommerz returned HTTP {Status}", (int)response.StatusCode);
                return new RawResponse(null, null, "Gateway returned HTTP " + (int)response.StatusCode);
            }
            try
            {
                using var doc = JsonDocument.Parse(text);
                return new RawResponse(text, doc.RootElement.Clone(), null);
            }
            catch (JsonException)
            {
                _log.LogWarning("SSLCommerz returned a non-JSON response");
                return new RawResponse(null, null, "Gateway returned an unreadable response");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Only the exception type is logged: messages can contain request details.
            _log.LogWarning("SSLCommerz request failed: {Type}", ex.GetType().Name);
            return new RawResponse(null, null, "Could not reach the payment gateway");
        }
    }

    private static GatewayValidation Unreachable(string error) =>
        new(false, null, null, null, null, null, null, null, null, null, null, error, null);

    private static string Redact(string text, string secret) =>
        string.IsNullOrEmpty(secret) || secret.Length < 4 ? text : text.Replace(secret, "***", StringComparison.Ordinal);

    private static string Cut(string? value, int max)
    {
        var v = value ?? string.Empty;
        return v.Length <= max ? v : v[..max];
    }

    private static string? Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var p)) return null;
        return p.ValueKind switch
        {
            JsonValueKind.String => p.GetString(),
            JsonValueKind.Number => p.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    private static decimal? Dec(JsonElement e, string name) =>
        decimal.TryParse(Str(e, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static int? Int(JsonElement e, string name) =>
        int.TryParse(Str(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
}
