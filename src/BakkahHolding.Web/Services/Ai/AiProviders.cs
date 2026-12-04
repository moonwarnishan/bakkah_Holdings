using System.Text;
using System.Text.Json;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.Services.Ai;

// =================================================================================================
// The four typed HttpClient protocol clients. Constructors take an HttpClient so tests can pass
// new HttpClient(fakeHandler) (the "fake-able HTTP handler seam") or register with
// AddHttpClient<T>().ConfigurePrimaryHttpMessageHandler(() => fake).
// =================================================================================================

/// <summary>Anthropic Messages API: POST /v1/messages, headers x-api-key + anthropic-version.</summary>
public sealed class AnthropicProvider : AiProviderBase
{
    public const string ApiVersionHeader = "2023-06-01";
    private static readonly AiProviderKind[] Kinds = { AiProviderKind.Anthropic };

    public AnthropicProvider(HttpClient http) : base(http) { }

    public override IReadOnlyCollection<AiProviderKind> Handles => Kinds;

    protected override string BuildUrl(AiConnection c)
    {
        var b = Base(c.BaseUrl, "https://api.anthropic.com");
        return b.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? b + "/messages" : b + "/v1/messages";
    }

    protected override void ApplyHeaders(HttpRequestMessage request, AiConnection c)
    {
        request.Headers.TryAddWithoutValidation("x-api-key", c.ApiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", ApiVersionHeader);
    }

    protected override string BuildBody(AiConnection c, AiCompletionRequest r)
    {
        if (string.IsNullOrWhiteSpace(c.Model)) throw new InvalidOperationException("model");
        var messages = r.Messages.Select(m => new Dictionary<string, object?>
        {
            ["role"] = string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
            ["content"] = m.Content
        }).ToList();
        return Json(new Dictionary<string, object?>
        {
            ["model"] = c.Model,
            ["max_tokens"] = Math.Clamp(c.MaxTokens, 1, 32000),
            ["temperature"] = Temp(c, 1.0),
            ["system"] = r.SystemPrompt,
            ["messages"] = messages
        });
    }

    protected override AiParsedResponse? ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return null;
        var sb = new StringBuilder();
        foreach (var part in content.EnumerateArray())
        {
            if (part.TryGetProperty("type", out var t) && t.GetString() == "text" && part.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String)
                sb.Append(tx.GetString());
        }
        root.TryGetProperty("usage", out var usage);
        return new AiParsedResponse(sb.ToString(), Int(usage, "input_tokens"), Int(usage, "output_tokens"));
    }
}

/// <summary>Wire format shared by every OpenAI chat-completions style endpoint (OpenAI, OpenRouter, custom, Azure).</summary>
internal static class OpenAiWire
{
    public static List<Dictionary<string, object?>> Messages(AiCompletionRequest r)
    {
        var list = new List<Dictionary<string, object?>>
        {
            new() { ["role"] = "system", ["content"] = r.SystemPrompt }
        };
        foreach (var m in r.Messages)
            list.Add(new() { ["role"] = string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user", ["content"] = m.Content });
        return list;
    }

    public static AiParsedResponse? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) return null;
        string? text = null;
        if (choices[0].TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.String) text = content.GetString();
            else if (content.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var part in content.EnumerateArray())
                    if (part.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String) sb.Append(tx.GetString());
                text = sb.ToString();
            }
        }
        root.TryGetProperty("usage", out var usage);
        return new AiParsedResponse(text, Int(usage, "prompt_tokens"), Int(usage, "completion_tokens"));
    }

    private static int Int(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n)
            ? Math.Max(0, n) : 0;
}

/// <summary>OpenAI chat completions, also serving OpenRouter (fixed base) and a custom OpenAI-compatible base URL.</summary>
public sealed class OpenAiProvider : AiProviderBase
{
    private static readonly AiProviderKind[] Kinds = { AiProviderKind.OpenAi, AiProviderKind.OpenRouter, AiProviderKind.CustomOpenAiCompatible };

    public OpenAiProvider(HttpClient http) : base(http) { }

    public override IReadOnlyCollection<AiProviderKind> Handles => Kinds;

    protected override string BuildUrl(AiConnection c)
    {
        var b = c.Provider switch
        {
            AiProviderKind.OpenRouter => "https://openrouter.ai/api/v1", // fixed on purpose
            AiProviderKind.CustomOpenAiCompatible => !string.IsNullOrWhiteSpace(c.BaseUrl) ? Base(c.BaseUrl, "") : throw new InvalidOperationException("base url"),
            _ => Base(c.BaseUrl, "https://api.openai.com/v1")
        };
        return b + "/chat/completions";
    }

    protected override void ApplyHeaders(HttpRequestMessage request, AiConnection c) =>
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + c.ApiKey);

    protected override string BuildBody(AiConnection c, AiCompletionRequest r)
    {
        if (string.IsNullOrWhiteSpace(c.Model)) throw new InvalidOperationException("model");
        var official = c.Provider == AiProviderKind.OpenAi;
        var body = new Dictionary<string, object?>
        {
            ["model"] = c.Model,
            ["messages"] = OpenAiWire.Messages(r)
        };
        // Reasoning models of the official API reject a custom temperature and the max_tokens name.
        var reasoning = official && IsReasoningModel(c.Model);
        if (!reasoning) body["temperature"] = Temp(c, 2.0);
        body[official ? "max_completion_tokens" : "max_tokens"] = Math.Clamp(c.MaxTokens, 1, 32000);
        if (r.JsonOutput && official) body["response_format"] = new Dictionary<string, object?> { ["type"] = "json_object" };
        return Json(body);
    }

    private static bool IsReasoningModel(string model)
    {
        var m = model.Trim().ToLowerInvariant();
        return m.StartsWith("o1") || m.StartsWith("o3") || m.StartsWith("o4") || m.StartsWith("gpt-5");
    }

    protected override AiParsedResponse? ParseResponse(string json) => OpenAiWire.Parse(json);
}

/// <summary>Azure OpenAI: {resource}/openai/deployments/{deployment}/chat/completions?api-version=..., header api-key.</summary>
public sealed class AzureOpenAiProvider : AiProviderBase
{
    public const string DefaultApiVersion = "2024-10-21";
    private static readonly AiProviderKind[] Kinds = { AiProviderKind.AzureOpenAi };

    public AzureOpenAiProvider(HttpClient http) : base(http) { }

    public override IReadOnlyCollection<AiProviderKind> Handles => Kinds;

    protected override string BuildUrl(AiConnection c)
    {
        if (string.IsNullOrWhiteSpace(c.BaseUrl)) throw new InvalidOperationException("base url");
        var version = string.IsNullOrWhiteSpace(c.ApiVersion) ? DefaultApiVersion : c.ApiVersion.Trim();
        return Base(c.BaseUrl, "") + "/openai/deployments/" + Segment(c.Deployment) + "/chat/completions?api-version=" + Uri.EscapeDataString(version);
    }

    protected override void ApplyHeaders(HttpRequestMessage request, AiConnection c) =>
        request.Headers.TryAddWithoutValidation("api-key", c.ApiKey);

    protected override string BuildBody(AiConnection c, AiCompletionRequest r)
    {
        var body = new Dictionary<string, object?>
        {
            ["messages"] = OpenAiWire.Messages(r),
            ["temperature"] = Temp(c, 2.0),
            ["max_tokens"] = Math.Clamp(c.MaxTokens, 1, 32000)
        };
        if (r.JsonOutput) body["response_format"] = new Dictionary<string, object?> { ["type"] = "json_object" };
        return Json(body);
    }

    protected override AiParsedResponse? ParseResponse(string json) => OpenAiWire.Parse(json);
}

/// <summary>Google Gemini generateContent. The key is the x-goog-api-key header, never part of the URL.</summary>
public sealed class GeminiProvider : AiProviderBase
{
    private static readonly AiProviderKind[] Kinds = { AiProviderKind.Gemini };

    public GeminiProvider(HttpClient http) : base(http) { }

    public override IReadOnlyCollection<AiProviderKind> Handles => Kinds;

    protected override string BuildUrl(AiConnection c) =>
        Base(c.BaseUrl, "https://generativelanguage.googleapis.com/v1beta") + "/models/" + Segment(c.Model) + ":generateContent";

    protected override void ApplyHeaders(HttpRequestMessage request, AiConnection c) =>
        request.Headers.TryAddWithoutValidation("x-goog-api-key", c.ApiKey);

    protected override string BuildBody(AiConnection c, AiCompletionRequest r)
    {
        var contents = r.Messages.Select(m => new Dictionary<string, object?>
        {
            ["role"] = string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
            ["parts"] = new[] { new Dictionary<string, object?> { ["text"] = m.Content } }
        }).ToList();
        var generation = new Dictionary<string, object?>
        {
            ["temperature"] = Temp(c, 2.0),
            ["maxOutputTokens"] = Math.Clamp(c.MaxTokens, 1, 32000)
        };
        if (r.JsonOutput) generation["responseMimeType"] = "application/json";
        return Json(new Dictionary<string, object?>
        {
            ["systemInstruction"] = new Dictionary<string, object?> { ["parts"] = new[] { new Dictionary<string, object?> { ["text"] = r.SystemPrompt } } },
            ["contents"] = contents,
            ["generationConfig"] = generation
        });
    }

    protected override AiParsedResponse? ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("candidates", out var cands) || cands.ValueKind != JsonValueKind.Array || cands.GetArrayLength() == 0) return null;
        var sb = new StringBuilder();
        if (cands[0].TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                // Skip "thought" parts of reasoning models.
                if (part.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True) continue;
                if (part.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String) sb.Append(tx.GetString());
            }
        }
        root.TryGetProperty("usageMetadata", out var usage);
        return new AiParsedResponse(sb.ToString(), Int(usage, "promptTokenCount"), Int(usage, "candidatesTokenCount") + Int(usage, "thoughtsTokenCount"));
    }
}

/// <summary>Picks the protocol client for a provider kind.</summary>
public sealed class AiProviderFactory : IAiProviderFactory
{
    private readonly IReadOnlyList<IAiProvider> _providers;

    public AiProviderFactory(IEnumerable<IAiProvider> providers) => _providers = providers.ToList();

    public IAiProvider Get(AiProviderKind kind) =>
        _providers.FirstOrDefault(p => p.Handles.Contains(kind))
        ?? throw new InvalidOperationException($"No AI provider client is registered for {kind}.");
}
