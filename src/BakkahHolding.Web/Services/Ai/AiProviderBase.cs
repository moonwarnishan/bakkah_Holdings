using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.Leads;

namespace BakkahHolding.Web.Services.Ai;

/// <summary>What a provider extracted from a successful response.</summary>
public readonly record struct AiParsedResponse(string? Text, int InputTokens, int OutputTokens);

/// <summary>
/// Common call pipeline for the typed provider clients: URL safety re-check at call time, one total time budget
/// (<c>TimeoutSeconds</c>, shared by all attempts), up to three attempts on 429 / 5xx / network errors with a short backoff,
/// no redirects, capped response, and error CLASS codes only (the provider body and headers are never stored, shown or logged).
/// The API key travels in a per-request header and is never put into a URL.
/// </summary>
public abstract class AiProviderBase : IAiProvider
{
    private const int MaxAttempts = 3;
    private static readonly Regex SafeSegment = new("^[A-Za-z0-9._-]{1,120}$", RegexOptions.Compiled);

    protected AiProviderBase(HttpClient http) => Http = http;

    protected HttpClient Http { get; }

    public abstract IReadOnlyCollection<AiProviderKind> Handles { get; }

    /// <summary>Full request URL. Throw <see cref="InvalidOperationException"/> when the connection is incomplete or unsafe.</summary>
    protected abstract string BuildUrl(AiConnection connection);

    protected abstract void ApplyHeaders(HttpRequestMessage request, AiConnection connection);

    protected abstract string BuildBody(AiConnection connection, AiCompletionRequest request);

    protected abstract AiParsedResponse? ParseResponse(string json);

    public async Task<AiCompletionResult> CompleteAsync(AiConnection connection, AiCompletionRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        AiCompletionResult Fail(string code) => new(false, null, 0, 0, code, (int)sw.ElapsedMilliseconds);

        if (!Handles.Contains(connection.Provider) || string.IsNullOrWhiteSpace(connection.ApiKey)) return Fail("bad_request");

        string url;
        string body;
        try
        {
            url = BuildUrl(connection);
            if (!AiSettingsService.IsSafeBaseUrl(url)) return Fail("blocked_url");
            body = BuildBody(connection, request);
        }
        catch (InvalidOperationException) { return Fail("bad_request"); }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(connection.TimeoutSeconds, 5, 120)));

        var code = "network";
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                ApplyHeaders(message, connection);
                using var response = await Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                var status = (int)response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    var json = await AiHttp.ReadCappedAsync(response, cts.Token);
                    if (json == null) return Fail("too_large");
                    AiParsedResponse? parsed;
                    try { parsed = ParseResponse(json); }
                    catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return Fail("bad_response"); }
                    if (parsed is not { } p || string.IsNullOrWhiteSpace(p.Text)) return Fail("empty");
                    return new AiCompletionResult(true, p.Text, p.InputTokens, p.OutputTokens, null, (int)sw.ElapsedMilliseconds);
                }

                code = Classify(status);
                if (status != 429 && status < 500) return Fail(code);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { return Fail("timeout"); }
            catch (HttpRequestException) { code = "network"; }

            if (attempt < MaxAttempts - 1)
            {
                try { await Task.Delay(TimeSpan.FromMilliseconds(600 * (attempt + 1)), cts.Token); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (OperationCanceledException) { return Fail("timeout"); }
            }
        }
        return Fail(code);
    }

    protected static string Classify(int status) => status switch
    {
        401 or 403 => "unauthorized",
        404 => "not_found",
        408 => "timeout",
        429 => "rate_limited",
        >= 300 and < 400 => "redirect",
        >= 400 and < 500 => "bad_request",
        _ => "server_error"
    };

    /// <summary>Validates a value that becomes part of a URL path (model, deployment). Prevents path / query injection.</summary>
    protected static string Segment(string? value)
    {
        var v = (value ?? string.Empty).Trim();
        if (v.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) v = v[7..];
        if (!SafeSegment.IsMatch(v)) throw new InvalidOperationException("unsafe path segment");
        return v;
    }

    /// <summary>Base URL (admin override or default) without trailing slash.</summary>
    protected static string Base(string? configured, string fallback)
    {
        var b = string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
        return b.TrimEnd('/');
    }

    protected static double Temp(AiConnection c, double max) => Math.Clamp(c.Temperature, 0, max);

    protected static string Json(Dictionary<string, object?> value) => JsonSerializer.Serialize(value);

    protected static int Int(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n)
            ? Math.Max(0, n) : 0;
}
