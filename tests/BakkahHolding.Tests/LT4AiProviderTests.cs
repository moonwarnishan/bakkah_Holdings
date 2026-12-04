using System.Diagnostics;
using System.Net;
using System.Text.Json;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Services.Ai;

namespace BakkahHolding.Tests;

/// <summary>
/// LT4: the five provider protocols (Anthropic, OpenAI, Gemini, Azure OpenAI, OpenRouter / custom) through fake HTTP handlers: request shape,
/// response parsing, key placement, retry / timeout / error classes. No network.
/// </summary>
public class LT4AiProviderTests
{
    private const string Secret = "sk-lt4-secret-key";

    private static AiConnection Conn(AiProviderKind kind, string model = "test-model", string? baseUrl = null, string? deployment = null,
        string? apiVersion = null, double temperature = 0.2, int timeout = 10) => new()
    {
        Provider = kind, Model = model, ApiKey = Secret, BaseUrl = baseUrl, Deployment = deployment, ApiVersion = apiVersion,
        Temperature = temperature, MaxTokens = 100, TimeoutSeconds = timeout
    };

    private static readonly AiCompletionRequest Req = new("system text", new[] { new AiMessage("user", "hello") });

    private const string OpenAiOk = "{\"choices\":[{\"message\":{\"content\":\"hey\"}}],\"usage\":{\"prompt_tokens\":2,\"completion_tokens\":1}}";

    private static IAiProvider Make(AiProviderKind kind, HttpMessageHandler handler)
    {
        var http = new HttpClient(handler);
        return kind switch
        {
            AiProviderKind.Anthropic => new AnthropicProvider(http),
            AiProviderKind.Gemini => new GeminiProvider(http),
            AiProviderKind.AzureOpenAi => new AzureOpenAiProvider(http),
            _ => new OpenAiProvider(http)
        };
    }

    private static string OkBody(AiProviderKind kind) => kind switch
    {
        AiProviderKind.Anthropic => "{\"content\":[{\"type\":\"text\",\"text\":\"ok\"}],\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}",
        AiProviderKind.Gemini => "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"ok\"}]}}]}",
        _ => OpenAiOk
    };

    private static AiConnection ConnFor(AiProviderKind kind) => kind switch
    {
        AiProviderKind.AzureOpenAi => Conn(kind, baseUrl: "https://res.openai.azure.com", deployment: "dep1"),
        AiProviderKind.CustomOpenAiCompatible => Conn(kind, baseUrl: "https://llm.example.com/v1"),
        _ => Conn(kind)
    };

    private static JsonElement Body(LT4Handler h, int i = 0) => JsonDocument.Parse(h.Bodies[i]).RootElement.Clone();

    // ---------------------------------------------------------------- request shape

    [Theory]
    [InlineData(AiProviderKind.Anthropic)]
    [InlineData(AiProviderKind.OpenAi)]
    [InlineData(AiProviderKind.Gemini)]
    [InlineData(AiProviderKind.AzureOpenAi)]
    [InlineData(AiProviderKind.OpenRouter)]
    [InlineData(AiProviderKind.CustomOpenAiCompatible)]
    public async Task Every_provider_sends_the_key_only_in_a_header_never_in_the_url_or_body(AiProviderKind kind)
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OkBody(kind));
        var result = await Make(kind, handler).CompleteAsync(ConnFor(kind), Req);

        Assert.True(result.Success, result.ErrorCode);
        var request = Assert.Single(handler.Requests);
        Assert.DoesNotContain(Secret, request.RequestUri!.ToString());
        Assert.DoesNotContain(Secret, handler.Bodies[0]);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Contains(request.Headers, h => h.Value.Any(v => v.Contains(Secret)));
        Assert.Equal("https", request.RequestUri.Scheme);
    }

    [Fact]
    public async Task Anthropic_body_has_model_limits_system_and_clamped_temperature()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OkBody(AiProviderKind.Anthropic));
        var req = new AiCompletionRequest("sys", new[] { new AiMessage("user", "q"), new AiMessage("assistant", "a"), new AiMessage("weird", "x") });
        await Make(AiProviderKind.Anthropic, handler).CompleteAsync(Conn(AiProviderKind.Anthropic, "claude-test", temperature: 5), req);

        var b = Body(handler);
        Assert.Equal("claude-test", b.GetProperty("model").GetString());
        Assert.Equal(100, b.GetProperty("max_tokens").GetInt32());
        Assert.Equal(1.0, b.GetProperty("temperature").GetDouble());
        Assert.Equal("sys", b.GetProperty("system").GetString());
        var roles = b.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()).ToArray();
        Assert.Equal(new[] { "user", "assistant", "user" }, roles);
    }

    [Fact]
    public async Task Anthropic_joins_text_blocks_and_ignores_other_block_types()
    {
        var json = "{\"content\":[{\"type\":\"text\",\"text\":\"A\"},{\"type\":\"tool_use\",\"name\":\"x\"},{\"type\":\"text\",\"text\":\"B\"}],\"usage\":{\"input_tokens\":7,\"output_tokens\":3}}";
        var result = await Make(AiProviderKind.Anthropic, LT4Handler.Json(HttpStatusCode.OK, json)).CompleteAsync(Conn(AiProviderKind.Anthropic), Req);
        Assert.Equal("AB", result.Text);
        Assert.Equal(7, result.InputTokens);
        Assert.Equal(3, result.OutputTokens);
    }

    [Fact]
    public async Task OpenAi_puts_system_first_and_uses_max_completion_tokens_and_json_mode()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi, "gpt-4o"), Req with { JsonOutput = true });

        var b = Body(handler);
        var first = b.GetProperty("messages")[0];
        Assert.Equal("system", first.GetProperty("role").GetString());
        Assert.Equal("system text", first.GetProperty("content").GetString());
        Assert.True(b.TryGetProperty("temperature", out _));
        Assert.True(b.TryGetProperty("max_completion_tokens", out _));
        Assert.False(b.TryGetProperty("max_tokens", out _));
        Assert.Equal("json_object", b.GetProperty("response_format").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("o3-mini")]
    [InlineData("gpt-5")]
    public async Task OpenAi_reasoning_models_get_no_custom_temperature(string model)
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi, model), Req);
        Assert.False(Body(handler).TryGetProperty("temperature", out _));
    }

    [Theory]
    [InlineData(AiProviderKind.OpenRouter)]
    [InlineData(AiProviderKind.CustomOpenAiCompatible)]
    public async Task Compatible_endpoints_use_max_tokens_and_never_json_mode(AiProviderKind kind)
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        await Make(kind, handler).CompleteAsync(ConnFor(kind), Req with { JsonOutput = true });

        var b = Body(handler);
        Assert.True(b.TryGetProperty("max_tokens", out _));
        Assert.False(b.TryGetProperty("max_completion_tokens", out _));
        Assert.False(b.TryGetProperty("response_format", out _));
    }

    [Fact]
    public async Task OpenRouter_endpoint_is_fixed_even_if_a_base_url_is_configured()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        await Make(AiProviderKind.OpenRouter, handler).CompleteAsync(Conn(AiProviderKind.OpenRouter, baseUrl: "https://evil.example/v1"), Req);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task Custom_endpoint_uses_the_configured_base_url_and_trims_the_trailing_slash()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        await Make(AiProviderKind.CustomOpenAiCompatible, handler).CompleteAsync(Conn(AiProviderKind.CustomOpenAiCompatible, baseUrl: "https://llm.example.com/v1/"), Req);
        Assert.Equal("https://llm.example.com/v1/chat/completions", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task Custom_endpoint_without_a_base_url_never_calls_out()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        var result = await Make(AiProviderKind.CustomOpenAiCompatible, handler).CompleteAsync(Conn(AiProviderKind.CustomOpenAiCompatible), Req);
        Assert.False(result.Success);
        Assert.Equal("bad_request", result.ErrorCode);
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task OpenAi_reads_array_content_parts()
    {
        var json = "{\"choices\":[{\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"one \"},{\"type\":\"text\",\"text\":\"two\"}]}}]}";
        var result = await Make(AiProviderKind.OpenAi, LT4Handler.Json(HttpStatusCode.OK, json)).CompleteAsync(Conn(AiProviderKind.OpenAi), Req);
        Assert.Equal("one two", result.Text);
    }

    [Fact]
    public async Task Gemini_body_maps_roles_system_instruction_and_json_mime_type()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OkBody(AiProviderKind.Gemini));
        var req = new AiCompletionRequest("sys", new[] { new AiMessage("user", "q"), new AiMessage("assistant", "a") }, true);
        await Make(AiProviderKind.Gemini, handler).CompleteAsync(Conn(AiProviderKind.Gemini, "gemini-test"), req);

        var b = Body(handler);
        Assert.Equal("sys", b.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("model", b.GetProperty("contents")[1].GetProperty("role").GetString());
        Assert.Equal("application/json", b.GetProperty("generationConfig").GetProperty("responseMimeType").GetString());
        Assert.Equal(100, b.GetProperty("generationConfig").GetProperty("maxOutputTokens").GetInt32());
    }

    [Fact]
    public async Task Gemini_skips_thought_parts_and_counts_thinking_tokens_as_output()
    {
        var json = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"secret reasoning\",\"thought\":true},{\"text\":\"answer\"}]}}],\"usageMetadata\":{\"promptTokenCount\":5,\"candidatesTokenCount\":2,\"thoughtsTokenCount\":4}}";
        var result = await Make(AiProviderKind.Gemini, LT4Handler.Json(HttpStatusCode.OK, json)).CompleteAsync(Conn(AiProviderKind.Gemini), Req);
        Assert.Equal("answer", result.Text);
        Assert.Equal(5, result.InputTokens);
        Assert.Equal(6, result.OutputTokens);
    }

    [Fact]
    public async Task Gemini_strips_the_models_prefix_and_rejects_a_model_that_could_alter_the_path()
    {
        var ok = LT4Handler.Json(HttpStatusCode.OK, OkBody(AiProviderKind.Gemini));
        await Make(AiProviderKind.Gemini, ok).CompleteAsync(Conn(AiProviderKind.Gemini, "models/gemini-x"), Req);
        Assert.EndsWith("/models/gemini-x:generateContent", ok.Requests[0].RequestUri!.AbsolutePath);

        var bad = LT4Handler.Json(HttpStatusCode.OK, "{}");
        var result = await Make(AiProviderKind.Gemini, bad).CompleteAsync(Conn(AiProviderKind.Gemini, "x/../../v1/files?key=1"), Req);
        Assert.False(result.Success);
        Assert.Equal(0, bad.Count);
    }

    [Fact]
    public async Task Azure_uses_the_configured_api_version_has_no_model_field_and_requires_a_base_url()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        await Make(AiProviderKind.AzureOpenAi, handler).CompleteAsync(
            Conn(AiProviderKind.AzureOpenAi, baseUrl: "https://res.openai.azure.com", deployment: "dep1", apiVersion: "2025-01-01 preview"), Req with { JsonOutput = true });

        Assert.Equal("https://res.openai.azure.com/openai/deployments/dep1/chat/completions?api-version=2025-01-01%20preview", handler.Requests[0].RequestUri!.OriginalString);
        var b = Body(handler);
        Assert.False(b.TryGetProperty("model", out _));
        Assert.Equal("json_object", b.GetProperty("response_format").GetProperty("type").GetString());

        var none = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        var result = await Make(AiProviderKind.AzureOpenAi, none).CompleteAsync(Conn(AiProviderKind.AzureOpenAi, deployment: "dep1"), Req);
        Assert.Equal("bad_request", result.ErrorCode);
        Assert.Equal(0, none.Count);
    }

    [Fact]
    public async Task A_missing_key_or_a_provider_kind_the_client_does_not_handle_makes_no_request()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, OpenAiOk);
        var noKey = new AiConnection { Provider = AiProviderKind.OpenAi, Model = "m", ApiKey = " ", MaxTokens = 10, TimeoutSeconds = 10 };
        Assert.Equal("bad_request", (await Make(AiProviderKind.OpenAi, handler).CompleteAsync(noKey, Req)).ErrorCode);
        Assert.Equal("bad_request", (await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.Anthropic), Req)).ErrorCode);
        Assert.Equal(0, handler.Count);
    }

    // ---------------------------------------------------------------- error classes, retry, timeout

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "unauthorized")]
    [InlineData(HttpStatusCode.Forbidden, "unauthorized")]
    [InlineData(HttpStatusCode.NotFound, "not_found")]
    [InlineData(HttpStatusCode.BadRequest, "bad_request")]
    [InlineData(HttpStatusCode.Found, "redirect")]
    public async Task Client_errors_are_classified_once_and_never_retried(HttpStatusCode status, string code)
    {
        var handler = LT4Handler.Json(status, "{\"error\":\"the key " + Secret + " is not valid\"}");
        var result = await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi), Req);

        Assert.False(result.Success);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(1, handler.Count);
        Assert.Null(result.Text);
        Assert.DoesNotContain(Secret, System.Text.Json.JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task A_transient_server_error_is_retried_and_then_succeeds()
    {
        var handler = LT4Handler.Sequence((HttpStatusCode.ServiceUnavailable, "{}"), (HttpStatusCode.OK, OpenAiOk));
        var result = await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi), Req);
        Assert.True(result.Success);
        Assert.Equal("hey", result.Text);
        Assert.Equal(2, handler.Count);
    }

    [Fact]
    public async Task Rate_limiting_is_retried_up_to_three_attempts_then_reported_as_rate_limited()
    {
        var handler = LT4Handler.Json((HttpStatusCode)429, "{\"error\":\"slow down\"}");
        var result = await Make(AiProviderKind.Anthropic, handler).CompleteAsync(Conn(AiProviderKind.Anthropic), Req);
        Assert.False(result.Success);
        Assert.Equal("rate_limited", result.ErrorCode);
        Assert.Equal(3, handler.Count);
    }

    [Fact]
    public async Task A_persistent_5xx_ends_as_server_error_after_three_attempts()
    {
        var handler = LT4Handler.Json(HttpStatusCode.InternalServerError, "boom " + Secret);
        var result = await Make(AiProviderKind.Gemini, handler).CompleteAsync(Conn(AiProviderKind.Gemini), Req);
        Assert.Equal("server_error", result.ErrorCode);
        Assert.Equal(3, handler.Count);
        Assert.DoesNotContain(Secret, System.Text.Json.JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task Network_failures_are_retried_and_reported_as_network_without_the_exception_text()
    {
        var handler = LT4Handler.Throwing(() => new HttpRequestException("connection refused while sending " + Secret));
        var result = await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi), Req);
        Assert.Equal("network", result.ErrorCode);
        Assert.Equal(3, handler.Count);
        Assert.DoesNotContain(Secret, System.Text.Json.JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task A_hanging_provider_times_out_within_the_configured_budget()
    {
        var handler = new LT4Handler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return LT4Handler.Reply(HttpStatusCode.OK, OpenAiOk);
        });
        var sw = Stopwatch.StartNew();
        var result = await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi, timeout: 5), Req);
        sw.Stop();

        Assert.False(result.Success);
        Assert.Equal("timeout", result.ErrorCode);
        Assert.Equal(1, handler.Count);
        Assert.InRange(sw.Elapsed.TotalSeconds, 4, 20);
    }

    [Fact]
    public async Task Caller_cancellation_is_propagated_not_swallowed_as_a_timeout()
    {
        var handler = new LT4Handler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return LT4Handler.Reply(HttpStatusCode.OK, OpenAiOk);
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi, timeout: 30), Req, cts.Token));
    }

    // ---------------------------------------------------------------- response handling

    [Theory]
    [InlineData("not json at all", "bad_response")]
    [InlineData("{\"choices\":[]}", "empty")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"   \"}}]}", "empty")]
    [InlineData("{\"unexpected\":true}", "empty")]
    public async Task Malformed_or_empty_answers_fail_with_a_class_code_and_are_not_retried(string body, string code)
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, body);
        var result = await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi), Req);
        Assert.False(result.Success);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(1, handler.Count);
    }

    [Fact]
    public async Task An_oversized_answer_is_refused()
    {
        var handler = LT4Handler.Json(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"content\":\"" + new string('a', AiHttp.MaxResponseBytes + 10) + "\"}}]}");
        var result = await Make(AiProviderKind.OpenAi, handler).CompleteAsync(Conn(AiProviderKind.OpenAi), Req);
        Assert.False(result.Success);
        Assert.Equal("too_large", result.ErrorCode);
    }

    [Fact]
    public async Task Negative_or_missing_usage_numbers_become_zero()
    {
        var json = "{\"choices\":[{\"message\":{\"content\":\"hi\"}}],\"usage\":{\"prompt_tokens\":-5}}";
        var result = await Make(AiProviderKind.OpenAi, LT4Handler.Json(HttpStatusCode.OK, json)).CompleteAsync(Conn(AiProviderKind.OpenAi), Req);
        Assert.True(result.Success);
        Assert.Equal(0, result.InputTokens);
        Assert.Equal(0, result.OutputTokens);
    }

    // ---------------------------------------------------------------- factory

    [Fact]
    public void Factory_routes_all_six_kinds_and_throws_for_an_unregistered_protocol()
    {
        var all = new AiProviderFactory(new IAiProvider[]
        {
            new AnthropicProvider(new HttpClient()), new OpenAiProvider(new HttpClient()),
            new AzureOpenAiProvider(new HttpClient()), new GeminiProvider(new HttpClient())
        });
        foreach (var kind in Enum.GetValues<AiProviderKind>())
            Assert.Contains(kind, all.Get(kind).Handles);

        var onlyAnthropic = new AiProviderFactory(new IAiProvider[] { new AnthropicProvider(new HttpClient()) });
        Assert.Throws<InvalidOperationException>(() => onlyAnthropic.Get(AiProviderKind.Gemini));
    }
}
