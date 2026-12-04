using System.Text.Json;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.Services.Ai;

/// <summary>
/// The feature layer. One call = permission (ai.use) -> feature switch -> caps -> lead through ILeadService.GetAsync(id, scope)
/// (visibility) -> hardened prompt -> PII masking -> provider -> output validation -> AiRun audit -> usage counters -> an "Ai" timeline entry
/// that names only the result type. AI only SUGGESTS: this class never sends mail, saves a lead field or changes a stage.
/// Error text from a provider is never returned or stored, only short class codes.
/// </summary>
public sealed class AiTextService : IAiTextService
{
    public const int MaxPastedChars = 8000;
    public const int MaxTranslateChars = 4000;

    private readonly IAiSettingsService _settings;
    private readonly IAiProviderFactory _providers;
    private readonly IAiRunLog _log;
    private readonly ILeadService _leads;
    private readonly ILeadActivityService _activities;
    private readonly IPermissionService _permissions;
    private readonly ILocalizer _l;
    private readonly ISiteSettings? _site;

    public AiTextService(
        IAiSettingsService settings, IAiProviderFactory providers, IAiRunLog log, ILeadService leads,
        ILeadActivityService activities, IPermissionService permissions, ILocalizer localizer, ISiteSettings? site = null)
    {
        _site = site;
        _settings = settings;
        _providers = providers;
        _log = log;
        _leads = leads;
        _activities = activities;
        _permissions = permissions;
        _l = localizer;
    }

    // ------------------------------------------------------------------------------------------------
    // Lead features
    // ------------------------------------------------------------------------------------------------

    public async Task<AiTextResult> SummarizeLeadAsync(int leadId, LeadScope scope, string userId, string language, CancellationToken ct = default)
    {
        var lang = Lang(language);
        return await RunLeadTextAsync(AiFeature.Summary, leadId, scope, userId, AiPromptBuilder.SummaryTask(lang), null, "ai.ui.activity.summary", ct);
    }

    public async Task<AiTextResult> SuggestReplyAsync(int leadId, LeadScope scope, string userId, string replyLanguage, string? intent, CancellationToken ct = default)
    {
        var lang = Lang(replyLanguage);
        return await RunLeadTextAsync(AiFeature.SuggestReply, leadId, scope, userId, AiPromptBuilder.ReplyTask(lang), intent, "ai.ui.activity.reply", ct, replyDraft: true);
    }

    public async Task<AiTextResult> NextBestActionAsync(int leadId, LeadScope scope, string userId, string language, CancellationToken ct = default)
    {
        var lang = Lang(language);
        return await RunLeadTextAsync(AiFeature.NextBestAction, leadId, scope, userId, AiPromptBuilder.NextActionTask(lang), null, "ai.ui.activity.nextAction", ct);
    }

    public async Task<AiScoreSuggestion> SuggestScoreAsync(int leadId, LeadScope scope, string userId, CancellationToken ct = default)
    {
        var open = await OpenAsync(AiFeature.ScoreAssist, userId, leadId, scope, ct);
        if (open.Failure != null) return new AiScoreSuggestion(false, null, null, null, open.Failure.ErrorKey, open.Failure.RunId);
        var ctx = open.Context!;

        var data = await BuildLeadDataAsync(ctx, scope, ct);
        var call = await CallAsync(ctx, AiFeature.ScoreAssist, userId, leadId,
            AiPromptBuilder.SystemPrompt + "\n\n" + AiPromptBuilder.ScoreTask,
            AiPromptBuilder.UserMessage(data), json: true, validate: t => AiOutput.ParseScore(t) != null, ct);
        if (!call.Success) return new AiScoreSuggestion(false, null, null, null, call.ErrorKey, call.RunId);

        var parsed = AiOutput.ParseScore(call.Text)!.Value;
        await LogActivityAsync(leadId, userId, "ai.ui.activity.score", AiFeature.ScoreAssist, call.RunId, ct);
        var reason = parsed.Reason == null ? null : AiOutput.CleanText(parsed.Reason, null, 300);
        return new AiScoreSuggestion(true, parsed.Score, parsed.Temperature, reason, null, call.RunId);
    }

    private IReadOnlyCollection<string> CompanyHosts()
    {
        try
        {
            var url = _site?.Current.Branding.WebsiteUrl;
            if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                var host = uri.Host.ToLowerInvariant();
                return new[] { host.StartsWith("www.") ? host[4..] : host };
            }
        }
        catch (Exception) { /* settings unavailable: no link is allowed */ }
        return Array.Empty<string>();
    }

    private async Task<AiTextResult> RunLeadTextAsync(
        AiFeature feature, int leadId, LeadScope scope, string userId, string task, string? staffRequest, string activityKey, CancellationToken ct, bool replyDraft = false)
    {
        var open = await OpenAsync(feature, userId, leadId, scope, ct);
        if (open.Failure != null) return AiTextResult.Fail(open.Failure.ErrorKey, open.Failure.RunId);
        var ctx = open.Context!;

        var data = await BuildLeadDataAsync(ctx, scope, ct);
        var user = AiPromptBuilder.UserMessage(data, ctx.Masker.Mask(staffRequest));
        var call = await CallAsync(ctx, feature, userId, leadId, AiPromptBuilder.SystemPrompt + "\n\n" + task, user, json: false, validate: null, ct);
        if (!call.Success) return AiTextResult.Fail(call.ErrorKey!, call.RunId);

        // A reply draft goes to the customer under the company name: links are limited to the company's own domain (the lead text,
        // which the sender controls, is never the allow-list). Any remaining link is flagged for the reviewer.
        var text = ctx.Masker.Unmask(replyDraft
            ? AiOutput.CleanText(call.Text, null, AiOutput.MaxTextChars, CompanyHosts())
            : AiOutput.CleanText(call.Text, data + " " + staffRequest));
        if (text.Length == 0) return AiTextResult.Fail("ai.err.invalidOutput", call.RunId);
        await LogActivityAsync(leadId, userId, activityKey, feature, call.RunId, ct);
        return new AiTextResult(true, text, null, call.RunId, replyDraft && AiOutput.ContainsLink(text));
    }

    // ------------------------------------------------------------------------------------------------
    // Features that are not bound to a lead
    // ------------------------------------------------------------------------------------------------

    public async Task<AiExtractedLead> ExtractLeadFieldsAsync(string pastedText, string userId, CancellationToken ct = default)
    {
        AiExtractedLead Fail(string key, long? runId = null) => new(false, null, null, null, null, null, null, null, null, null, key, runId);

        var cleaned = AiPromptBuilder.Sanitize(pastedText, MaxPastedChars);
        if (cleaned.Length == 0) return Fail("ai.ui.err.empty");
        if ((pastedText ?? string.Empty).Length > MaxPastedChars * 2) return Fail("ai.ui.err.tooLong");

        var open = await OpenAsync(AiFeature.ExtractFields, userId, null, null, ct);
        if (open.Failure != null) return Fail(open.Failure.ErrorKey, open.Failure.RunId);
        var ctx = open.Context!;

        // The provider only ever sees tokens for phone / email; the originals are restored locally from this call's map.
        var masked = ctx.Masker.Mask(cleaned);
        var call = await CallAsync(ctx, AiFeature.ExtractFields, userId, null,
            AiPromptBuilder.SystemPrompt + "\n\n" + AiPromptBuilder.ExtractTask,
            AiPromptBuilder.UserMessage(masked), json: true, validate: t => AiOutput.ParseObject(t) is { } d && Dispose(d), ct);
        if (!call.Success) return Fail(call.ErrorKey!, call.RunId);

        var parsed = AiOutput.ParseExtract(call.Text, ctx.Masker.Unmask);
        if (parsed == null) return Fail("ai.err.invalidOutput", call.RunId);

        // Deterministic fallback for contact keys the model missed (never trust the model for the only contact value).
        var phone = parsed.Phone ?? AiPiiMasker.FirstPhone(cleaned);
        var email = parsed.Email ?? AiPiiMasker.FirstEmail(cleaned);
        return parsed with { Phone = phone, Email = email, RunId = call.RunId };
    }

    public async Task<AiTextResult> TranslateAsync(string text, string targetLanguage, string userId, CancellationToken ct = default)
    {
        var lang = Lang(targetLanguage);
        var cleaned = AiPromptBuilder.Sanitize(text, MaxTranslateChars + 1);
        if (cleaned.Length == 0) return AiTextResult.Fail("ai.ui.err.empty");
        if (cleaned.Length > MaxTranslateChars) return AiTextResult.Fail("ai.ui.err.tooLong");

        var open = await OpenAsync(AiFeature.Translate, userId, null, null, ct);
        if (open.Failure != null) return AiTextResult.Fail(open.Failure.ErrorKey, open.Failure.RunId);
        var ctx = open.Context!;

        var masked = ctx.Masker.Mask(cleaned);
        var call = await CallAsync(ctx, AiFeature.Translate, userId, null,
            AiPromptBuilder.SystemPrompt + "\n\n" + AiPromptBuilder.TranslateTask(lang),
            AiPromptBuilder.UserMessage(masked), json: false, validate: null, ct);
        if (!call.Success) return AiTextResult.Fail(call.ErrorKey!, call.RunId);

        var result = ctx.Masker.Unmask(AiOutput.CleanText(call.Text, cleaned));
        return result.Length == 0 ? AiTextResult.Fail("ai.err.invalidOutput", call.RunId) : new AiTextResult(true, result, null, call.RunId);
    }

    public async Task<AiTestResult> TestConnectionAsync(AiProviderKind? provider, string userId, CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        var kind = provider ?? settings.ActiveProvider;
        var conn = await _settings.GetConnectionAsync(kind, ct);
        if (conn == null)
        {
            await _log.WriteAsync(new AiRunEntry(userId, AiFeature.TestConnection, kind, null, null, 0, 0, 0, AiRunStatus.Disabled, "no_connection", 0, false, null, null), ct);
            return new AiTestResult(false, "no_connection", 0, null);
        }

        // Same key, but a tiny answer and a short timeout.
        var probe = new AiConnection
        {
            Provider = conn.Provider, Model = conn.Model, BaseUrl = conn.BaseUrl, ApiKey = conn.ApiKey, ApiVersion = conn.ApiVersion,
            Deployment = conn.Deployment, Temperature = 0, MaxTokens = 64, TimeoutSeconds = Math.Clamp(conn.TimeoutSeconds, 5, 20)
        };
        AiCompletionResult res;
        try
        {
            res = await _providers.Get(kind).CompleteAsync(probe,
                new AiCompletionRequest("You are a connectivity probe.", new[] { new AiMessage("user", AiPromptBuilder.TestUserMessage) }), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { res = new AiCompletionResult(false, null, 0, 0, "error", 0); }

        decimal cost = 0;
        if (res.Success) cost = await SafeRecordUsageAsync(kind, res.InputTokens, res.OutputTokens, ct);
        await _log.WriteAsync(new AiRunEntry(userId, AiFeature.TestConnection, kind, conn.Model, null, res.InputTokens, res.OutputTokens, cost,
            res.Success ? AiRunStatus.Success : AiRunStatus.Failed, res.ErrorCode, res.DurationMs, false, null, null), ct);
        return new AiTestResult(res.Success, res.ErrorCode, res.DurationMs, conn.Model);
    }

    // ------------------------------------------------------------------------------------------------
    // Pipeline pieces
    // ------------------------------------------------------------------------------------------------

    private sealed record Failure(string ErrorKey, long? RunId);

    private sealed class CallContext
    {
        public required AiSettingsModel Settings { get; init; }
        public required AiConnection Connection { get; init; }
        public required AiPiiMasker Masker { get; init; }
        public Lead? Lead { get; init; }
    }

    private sealed record Opened(CallContext? Context, Failure? Failure);

    private sealed record CallOutcome(bool Success, string? Text, string? ErrorKey, long? RunId);

    private async Task<Opened> OpenAsync(AiFeature feature, string userId, int? leadId, LeadScope? scope, CancellationToken ct)
    {
        var settings = await _settings.GetAsync(ct);
        var provider = settings.ActiveProvider;

        async Task<Opened> Block(string key, AiRunStatus status, string code, bool keepLeadId = true)
        {
            var id = await _log.WriteAsync(new AiRunEntry(string.IsNullOrEmpty(userId) ? null : userId, feature, provider, null, keepLeadId ? leadId : null, 0, 0, 0, status, code, 0, false, null, null), ct);
            return new Opened(null, new Failure(key, id));
        }

        // 1. permission
        var perms = string.IsNullOrEmpty(userId) ? null : await _permissions.GetUserPermissionsAsync(userId, ct);
        if (perms == null || !perms.Contains(Permissions.Ai.Use)) return await Block("ai.err.forbidden", AiRunStatus.Blocked, "forbidden");

        // 2. feature switch (+ a usable connection)
        if (!await _settings.IsFeatureAvailableAsync(feature, ct))
        {
            var key = !settings.Enabled ? "ai.err.disabled"
                : !(settings.Features.TryGetValue(feature, out var on) && on) ? "ai.err.featureOff"
                : "ai.err.noConnection";
            return await Block(key, AiRunStatus.Disabled, "unavailable");
        }

        // 3. monthly caps
        var caps = await _settings.CheckCapsAsync(ct);
        if (!caps.Allowed) return await Block(caps.ErrorKey ?? "ai.err.capRuns", AiRunStatus.CapReached, "cap");

        var conn = await _settings.GetActiveConnectionAsync(ct);
        if (conn == null) return await Block("ai.err.noConnection", AiRunStatus.Disabled, "no_connection");

        // 4. the lead, only through the scope-checked service (outside the scope = not found)
        Lead? lead = null;
        if (leadId.HasValue)
        {
            lead = scope == null ? null : await _leads.GetAsync(leadId.Value, scope, ct);
            if (lead == null) return await Block("leads.err.notFound", AiRunStatus.Blocked, "lead_unavailable", keepLeadId: false); // never record an out-of-scope lead id
            if (lead.AnonymizedAt != null) return await Block("ai.ui.err.anonymized", AiRunStatus.Blocked, "anonymized");
        }

        return new Opened(new CallContext { Settings = settings, Connection = conn, Masker = new AiPiiMasker(settings.MaskPii), Lead = lead }, null);
    }

    private async Task<string> BuildLeadDataAsync(CallContext ctx, LeadScope scope, CancellationToken ct)
    {
        var lead = ctx.Lead!;
        IReadOnlyList<LeadActivity> activities;
        try { activities = await _activities.ListAsync(lead.Id, scope, null, AiPromptBuilder.MaxActivities * 2, null, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { activities = Array.Empty<LeadActivity>(); }
        return AiPromptBuilder.LeadData(lead, activities, ctx.Masker.Mask, includeContact: !ctx.Masker.Enabled);
    }

    private async Task<CallOutcome> CallAsync(
        CallContext ctx, AiFeature feature, string userId, int? leadId, string system, string userContent,
        bool json, Func<string, bool>? validate, CancellationToken ct)
    {
        AiCompletionResult res;
        try
        {
            res = await _providers.Get(ctx.Connection.Provider).CompleteAsync(
                ctx.Connection, new AiCompletionRequest(system, new[] { new AiMessage("user", userContent) }, json), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { res = new AiCompletionResult(false, null, 0, 0, "error", 0); }

        var success = res.Success && !string.IsNullOrWhiteSpace(res.Text);
        var code = res.ErrorCode;
        if (success && validate != null && !validate(res.Text!)) { success = false; code = "invalid_output"; }
        if (!success && code == null) code = "empty";

        decimal cost = 0;
        if (res.Success || res.InputTokens > 0 || res.OutputTokens > 0)
            cost = await SafeRecordUsageAsync(ctx.Connection.Provider, res.InputTokens, res.OutputTokens, ct);

        var store = ctx.Settings.StorePrompts;
        var runId = await _log.WriteAsync(new AiRunEntry(
            userId, feature, ctx.Connection.Provider, ctx.Connection.Model, leadId, res.InputTokens, res.OutputTokens, cost,
            success ? AiRunStatus.Success : AiRunStatus.Failed, success ? null : code, res.DurationMs, ctx.Masker.Enabled,
            store ? system + "\n\n" + userContent : null, store ? res.Text : null), ct);

        if (success) return new CallOutcome(true, res.Text, null, runId);
        var key = code switch { "timeout" => "ai.err.timeout", "invalid_output" => "ai.err.invalidOutput", _ => "ai.err.failed" };
        return new CallOutcome(false, null, key, runId);
    }

    private async Task<decimal> SafeRecordUsageAsync(AiProviderKind provider, int input, int output, CancellationToken ct)
    {
        try { return await _settings.RecordUsageAsync(provider, input, output, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return 0; }
    }

    /// <summary>Timeline entry that records WHAT kind of suggestion was produced, never its text.</summary>
    private async Task LogActivityAsync(int leadId, string userId, string titleKey, AiFeature feature, long? runId, CancellationToken ct)
    {
        try
        {
            // The timeline is written only by people who may edit the lead; for a view-only user the run stays in AiRun.
            var perms = await _permissions.GetUserPermissionsAsync(userId, ct);
            if (perms == null || !perms.Contains(Permissions.Leads.Edit)) return;
            await _activities.AddAsync(new LeadActivityRequest
            {
                LeadId = leadId,
                Type = LeadActivityType.Ai,
                Title = _l[titleKey],
                DataJson = JsonSerializer.Serialize(new { feature = feature.ToString(), runId }),
                ActorUserId = userId
            }, saveChanges: true, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { /* the suggestion is still valid; the audit row exists in AiRun */ }
    }

    private static string Lang(string? language) => string.Equals(language?.Trim(), "bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en";

    private static bool Dispose(JsonDocument doc)
    {
        doc.Dispose();
        return true;
    }
}
