using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// AI (LM6 implements providers, IAiTextService and the screens; FOUNDATION implements IAiSettingsService)
// Rules: AI only SUGGESTS. It never sends an email, saves a field or changes data; the UI shows the suggestion and the
// user clicks confirm, which calls the normal (permission-checked) service. Lead text is UNTRUSTED data: it goes in a
// clearly delimited data block, the system prompt says instructions inside it must be ignored, no secrets are ever in a prompt.
// =================================================================================================

public sealed class AiProviderConfig
{
    public string? Model { get; set; }
    /// <summary>Required for Azure OpenAI (resource endpoint) and Custom OpenAI-compatible; optional override for the others.</summary>
    public string? BaseUrl { get; set; }
    /// <summary>Azure OpenAI api-version query value.</summary>
    public string? ApiVersion { get; set; }
    /// <summary>Azure OpenAI deployment name.</summary>
    public string? Deployment { get; set; }
    /// <summary>True when an encrypted key is stored for this provider. The key itself is never exposed.</summary>
    public bool HasApiKey { get; set; }
}

/// <summary>Settings as shown on the AI settings screen. Contains NO secrets.</summary>
public sealed class AiSettingsModel
{
    /// <summary>Master switch. Default off.</summary>
    public bool Enabled { get; set; }
    public AiProviderKind ActiveProvider { get; set; } = AiProviderKind.Anthropic;
    /// <summary>One entry per provider so the admin can keep several keys and switch the active one.</summary>
    public Dictionary<AiProviderKind, AiProviderConfig> Providers { get; set; } = new();
    public double Temperature { get; set; } = 0.3;
    public int MaxTokens { get; set; } = 800;
    public int TimeoutSeconds { get; set; } = 30;
    /// <summary>Per-feature switches (all off until the admin enables them).</summary>
    public Dictionary<AiFeature, bool> Features { get; set; } = new();
    /// <summary>Mask phone numbers and emails before sending lead text to the provider. Default on.</summary>
    public bool MaskPii { get; set; } = true;
    /// <summary>Keep prompt and response text in AiRun rows (masked when MaskPii). Default off.</summary>
    public bool StorePrompts { get; set; }
    /// <summary>Monthly caps; 0 = no cap.</summary>
    public int MonthlyRunCap { get; set; }
    public long MonthlyTokenCap { get; set; }
    public decimal MonthlyCostCap { get; set; }
    /// <summary>Admin-entered prices (per 1,000,000 tokens, in the cost currency) used only to ESTIMATE cost. 0 = unknown (cost 0).</summary>
    public decimal InputCostPerMillionTokens { get; set; }
    public decimal OutputCostPerMillionTokens { get; set; }
}

/// <summary>What the settings screen posts. A key is changed only when present in NewApiKeys (non-empty); ClearKeysFor removes keys.</summary>
public sealed class AiSettingsSave
{
    public required AiSettingsModel Settings { get; init; }
    public IReadOnlyDictionary<AiProviderKind, string?> NewApiKeys { get; init; } = new Dictionary<AiProviderKind, string?>();
    public IReadOnlyCollection<AiProviderKind> ClearKeysFor { get; init; } = Array.Empty<AiProviderKind>();
}

/// <summary>
/// Server-side connection details including the decrypted API key. NEVER send to a browser, log or audit. ToString is redacted
/// on purpose so an accidental interpolation cannot leak the key.
/// </summary>
public sealed class AiConnection
{
    public required AiProviderKind Provider { get; init; }
    public required string Model { get; init; }
    public string? BaseUrl { get; init; }
    public required string ApiKey { get; init; }
    public string? ApiVersion { get; init; }
    public string? Deployment { get; init; }
    public double Temperature { get; init; }
    public int MaxTokens { get; init; }
    public int TimeoutSeconds { get; init; }

    public override string ToString() => $"AiConnection({Provider}, {Model}, key=redacted)";
}

public sealed record AiUsageSummary(
    string Period, int Runs, long InputTokens, long OutputTokens, decimal EstimatedCost,
    int RunCap, long TokenCap, decimal CostCap);

public sealed record AiCapCheck(bool Allowed, string? ErrorKey);

public interface IAiSettingsService
{
    /// <summary>Settings without secrets (HasApiKey flags only).</summary>
    Task<AiSettingsModel> GetAsync(CancellationToken ct = default);

    /// <summary>Validates (ranges, https base URLs, known enums) and saves. Keys are encrypted with ISecretProtector (setting keys contain "apikey" so the audit interceptor hides them). Needs ai.settings at the controller.</summary>
    Task SaveAsync(AiSettingsSave save, string actorUserId, CancellationToken ct = default);

    /// <summary>Connection for the ACTIVE provider with the decrypted key; null when disabled, no key or no model.</summary>
    Task<AiConnection?> GetActiveConnectionAsync(CancellationToken ct = default);

    /// <summary>Connection for a specific provider (used by test-connection of a not-yet-active provider); null when no key.</summary>
    Task<AiConnection?> GetConnectionAsync(AiProviderKind provider, CancellationToken ct = default);

    /// <summary>Master switch + feature switch + a usable connection.</summary>
    Task<bool> IsFeatureAvailableAsync(AiFeature feature, CancellationToken ct = default);

    Task<AiUsageSummary> GetUsageAsync(CancellationToken ct = default);

    /// <summary>Checks the monthly run / token / cost caps against the current month usage.</summary>
    Task<AiCapCheck> CheckCapsAsync(CancellationToken ct = default);

    /// <summary>Atomically adds to the current month counter (optimistic concurrency retry). Returns the estimated cost used.</summary>
    Task<decimal> RecordUsageAsync(AiProviderKind provider, int inputTokens, int outputTokens, CancellationToken ct = default);
}

// ---- Provider layer ----

public sealed record AiMessage(string Role, string Content);

/// <summary>Role is "user" or "assistant". The system prompt is separate (providers map it to their own field).</summary>
public sealed record AiCompletionRequest(string SystemPrompt, IReadOnlyList<AiMessage> Messages, bool JsonOutput = false);

/// <summary>ErrorCode is a short class like timeout, unauthorized, rate_limited, bad_request, server_error, network, empty. Never the provider body.</summary>
public sealed record AiCompletionResult(bool Success, string? Text, int InputTokens, int OutputTokens, string? ErrorCode, int DurationMs);

/// <summary>One implementation per protocol, each a typed HttpClient: Anthropic Messages; OpenAI chat completions (also OpenRouter and Custom base URL); Gemini generateContent; Azure OpenAI.</summary>
public interface IAiProvider
{
    IReadOnlyCollection<AiProviderKind> Handles { get; }
    Task<AiCompletionResult> CompleteAsync(AiConnection connection, AiCompletionRequest request, CancellationToken ct = default);
}

public interface IAiProviderFactory
{
    IAiProvider Get(AiProviderKind kind);
}

// ---- Feature layer (IAiTextService) ----

public sealed record AiTextResult(bool Success, string? Text, string? ErrorKey, long? RunId, bool HasLinks = false)
{
    public static AiTextResult Fail(string errorKey, long? runId = null) => new(false, null, errorKey, runId);
}

public sealed record AiScoreSuggestion(bool Success, int? SuggestedScore, LeadTemperature? SuggestedTemperature, string? Reason, string? ErrorKey, long? RunId);

/// <summary>Fields found in pasted text. Everything is a SUGGESTION that pre-fills the quick-add form; nothing is saved.</summary>
public sealed record AiExtractedLead(
    bool Success, string? Name, string? Phone, string? Email, string? Message, LeadInterestType? InterestType,
    string? PreferredArea, decimal? BudgetMin, decimal? BudgetMax, string? Language, string? ErrorKey, long? RunId);

public sealed record AiTestResult(bool Success, string? ErrorCode, int DurationMs, string? Model);

/// <summary>
/// Every method: checks ai.use for the user (IPermissionService), the feature switch and caps, loads the lead ONLY through
/// ILeadService.GetAsync(id, scope) (so visibility applies; outside scope = leads.err.notFound), masks PII when enabled, calls the
/// provider with a hardened prompt, validates/cleans the output (strip control chars, length cap, JSON schema for structured
/// features), writes an AiRun row (and an Ai timeline activity for lead features) and records usage.
/// </summary>
public interface IAiTextService
{
    Task<AiTextResult> SummarizeLeadAsync(int leadId, LeadScope scope, string userId, string language, CancellationToken ct = default);
    Task<AiTextResult> SuggestReplyAsync(int leadId, LeadScope scope, string userId, string replyLanguage, string? intent, CancellationToken ct = default);
    Task<AiTextResult> NextBestActionAsync(int leadId, LeadScope scope, string userId, string language, CancellationToken ct = default);
    Task<AiScoreSuggestion> SuggestScoreAsync(int leadId, LeadScope scope, string userId, CancellationToken ct = default);
    Task<AiExtractedLead> ExtractLeadFieldsAsync(string pastedText, string userId, CancellationToken ct = default);
    Task<AiTextResult> TranslateAsync(string text, string targetLanguage, string userId, CancellationToken ct = default);

    /// <summary>Sends a tiny fixed prompt with the given (or active) provider. Needs ai.settings at the controller. Records an AiRun with feature TestConnection.</summary>
    Task<AiTestResult> TestConnectionAsync(AiProviderKind? provider, string userId, CancellationToken ct = default);
}
