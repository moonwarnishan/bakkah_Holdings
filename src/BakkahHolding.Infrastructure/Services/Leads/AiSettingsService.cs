using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// AI configuration + monthly usage counters. FOUNDATION-OWNED. API keys are encrypted with ISecretProtector and stored in
/// Setting rows whose key contains "apikey" (the audit interceptor then hides the value). Keys are returned ONLY by
/// GetActiveConnectionAsync / GetConnectionAsync for server-side provider calls.
/// </summary>
public sealed class AiSettingsService : IAiSettingsService
{
    private const string Group = "ai";
    private const string CacheKey = "ai.settings.model";

    private readonly ApplicationDbContext _db;
    private readonly ISecretProtector _protector;
    private readonly IMemoryCache _cache;

    public AiSettingsService(ApplicationDbContext db, ISecretProtector protector, IMemoryCache cache)
    {
        _db = db;
        _protector = protector;
        _cache = cache;
    }

    // ---- keys
    private static string P(AiProviderKind k, string field) => $"ai.provider.{k}.{field}";
    private static string KeyRow(AiProviderKind k) => $"ai.apikey.{k}.encrypted";
    private static string FeatureRow(AiFeature f) => $"ai.feature.{f}";

    private static readonly AiFeature[] ConfigurableFeatures =
    {
        AiFeature.Summary, AiFeature.SuggestReply, AiFeature.NextBestAction, AiFeature.ScoreAssist, AiFeature.ExtractFields, AiFeature.Translate
    };

    public async Task<AiSettingsModel> GetAsync(CancellationToken ct = default)
    {
        var d = await SettingRows.LoadAsync(_db, "ai.", ct);
        var def = new AiSettingsModel();
        var m = new AiSettingsModel
        {
            Enabled = SettingRows.Bool(d, "ai.enabled", false),
            ActiveProvider = Enum.TryParse<AiProviderKind>(SettingRows.Str(d, "ai.provider.active", ""), out var ap) && Enum.IsDefined(ap) ? ap : def.ActiveProvider,
            Temperature = SettingRows.Dbl(d, "ai.temperature", def.Temperature),
            MaxTokens = SettingRows.Int(d, "ai.maxTokens", def.MaxTokens),
            TimeoutSeconds = SettingRows.Int(d, "ai.timeoutSeconds", def.TimeoutSeconds),
            MaskPii = SettingRows.Bool(d, "ai.maskPii", true),
            StorePrompts = SettingRows.Bool(d, "ai.storePrompts", false),
            MonthlyRunCap = SettingRows.Int(d, "ai.cap.runs", 0),
            MonthlyTokenCap = SettingRows.Long(d, "ai.cap.tokens", 0),
            MonthlyCostCap = SettingRows.Dec(d, "ai.cap.cost", 0),
            InputCostPerMillionTokens = SettingRows.Dec(d, "ai.price.input", 0),
            OutputCostPerMillionTokens = SettingRows.Dec(d, "ai.price.output", 0)
        };
        foreach (var kind in Enum.GetValues<AiProviderKind>())
        {
            m.Providers[kind] = new AiProviderConfig
            {
                Model = Blank(SettingRows.Str(d, P(kind, "model"), "")),
                BaseUrl = Blank(SettingRows.Str(d, P(kind, "baseUrl"), "")),
                ApiVersion = Blank(SettingRows.Str(d, P(kind, "apiVersion"), "")),
                Deployment = Blank(SettingRows.Str(d, P(kind, "deployment"), "")),
                HasApiKey = !string.IsNullOrEmpty(SettingRows.Str(d, KeyRow(kind), ""))
            };
        }
        foreach (var f in ConfigurableFeatures) m.Features[f] = SettingRows.Bool(d, FeatureRow(f), false);
        Normalize(m);
        return m;
    }

    public async Task SaveAsync(AiSettingsSave save, string actorUserId, CancellationToken ct = default)
    {
        var s = save.Settings;
        Normalize(s);
        var current = await GetAsync(ct);
        var endpointChanged = new HashSet<AiProviderKind>();

        var rows = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ai.enabled"] = SettingRows.B(s.Enabled),
            ["ai.provider.active"] = s.ActiveProvider.ToString(),
            ["ai.temperature"] = SettingRows.F(s.Temperature),
            ["ai.maxTokens"] = SettingRows.I(s.MaxTokens),
            ["ai.timeoutSeconds"] = SettingRows.I(s.TimeoutSeconds),
            ["ai.maskPii"] = SettingRows.B(s.MaskPii),
            ["ai.storePrompts"] = SettingRows.B(s.StorePrompts),
            ["ai.cap.runs"] = SettingRows.I(s.MonthlyRunCap),
            ["ai.cap.tokens"] = SettingRows.L(s.MonthlyTokenCap),
            ["ai.cap.cost"] = SettingRows.D(s.MonthlyCostCap),
            ["ai.price.input"] = SettingRows.D(s.InputCostPerMillionTokens),
            ["ai.price.output"] = SettingRows.D(s.OutputCostPerMillionTokens)
        };
        foreach (var kind in Enum.GetValues<AiProviderKind>())
        {
            s.Providers.TryGetValue(kind, out var cfg);
            cfg ??= new AiProviderConfig();
            if (!string.IsNullOrWhiteSpace(cfg.BaseUrl) && !IsSafeBaseUrl(cfg.BaseUrl!))
                throw new ArgumentException("ai.err.baseUrl");
            // The stored key is bound to the endpoint it was entered for: moving the URL / API version / deployment would otherwise
            // send the saved key to a new host. A changed endpoint therefore drops the stored key unless a new one is posted.
            if (current.Providers.TryGetValue(kind, out var old)
                && (!SameText(old.BaseUrl, cfg.BaseUrl) || !SameText(old.ApiVersion, cfg.ApiVersion) || !SameText(old.Deployment, cfg.Deployment)))
                endpointChanged.Add(kind);
            rows[P(kind, "model")] = cfg.Model?.Trim() ?? "";
            rows[P(kind, "baseUrl")] = cfg.BaseUrl?.Trim() ?? "";
            rows[P(kind, "apiVersion")] = cfg.ApiVersion?.Trim() ?? "";
            rows[P(kind, "deployment")] = cfg.Deployment?.Trim() ?? "";
        }
        foreach (var f in ConfigurableFeatures)
            rows[FeatureRow(f)] = SettingRows.B(s.Features.TryGetValue(f, out var on) && on);

        // Keys: change only when a non-empty new key is posted; clear on request; cleared when the endpoint moved. Never echoed back.
        foreach (var kind in endpointChanged) rows[KeyRow(kind)] = "";
        foreach (var (kind, plain) in save.NewApiKeys)
        {
            if (string.IsNullOrWhiteSpace(plain)) continue;
            rows[KeyRow(kind)] = _protector.Protect(plain.Trim());
        }
        foreach (var kind in save.ClearKeysFor) rows[KeyRow(kind)] = "";

        await SettingRows.UpsertAsync(_db, Group, rows, ct);
        await _db.SaveChangesAsync(ct);
        _cache.Remove(CacheKey);
    }

    public async Task<AiConnection?> GetActiveConnectionAsync(CancellationToken ct = default)
    {
        var m = await GetAsync(ct);
        if (!m.Enabled) return null;
        return await BuildConnectionAsync(m, m.ActiveProvider, ct);
    }

    public async Task<AiConnection?> GetConnectionAsync(AiProviderKind provider, CancellationToken ct = default)
    {
        var m = await GetAsync(ct);
        return await BuildConnectionAsync(m, provider, ct);
    }

    private async Task<AiConnection?> BuildConnectionAsync(AiSettingsModel m, AiProviderKind provider, CancellationToken ct)
    {
        if (!m.Providers.TryGetValue(provider, out var cfg) || !cfg.HasApiKey) return null;
        var model = cfg.Model ?? cfg.Deployment;
        if (string.IsNullOrWhiteSpace(model)) return null;
        if (provider == AiProviderKind.AzureOpenAi && (string.IsNullOrWhiteSpace(cfg.BaseUrl) || string.IsNullOrWhiteSpace(cfg.Deployment))) return null;
        if (provider == AiProviderKind.CustomOpenAiCompatible && string.IsNullOrWhiteSpace(cfg.BaseUrl)) return null;

        var encrypted = await _db.Settings.AsNoTracking().Where(x => x.Key == KeyRow(provider)).Select(x => x.Value).FirstOrDefaultAsync(ct);
        var key = _protector.Unprotect(encrypted);
        if (string.IsNullOrWhiteSpace(key)) return null;

        return new AiConnection
        {
            Provider = provider,
            Model = model,
            BaseUrl = cfg.BaseUrl,
            ApiKey = key,
            ApiVersion = cfg.ApiVersion,
            Deployment = cfg.Deployment,
            Temperature = m.Temperature,
            MaxTokens = m.MaxTokens,
            TimeoutSeconds = m.TimeoutSeconds
        };
    }

    public async Task<bool> IsFeatureAvailableAsync(AiFeature feature, CancellationToken ct = default)
    {
        var m = await GetAsync(ct);
        if (!m.Enabled) return false;
        if (feature != AiFeature.TestConnection && !(m.Features.TryGetValue(feature, out var on) && on)) return false;
        return m.Providers.TryGetValue(m.ActiveProvider, out var cfg) && cfg.HasApiKey
            && !string.IsNullOrWhiteSpace(cfg.Model ?? cfg.Deployment);
    }

    public async Task<AiUsageSummary> GetUsageAsync(CancellationToken ct = default)
    {
        var m = await GetAsync(ct);
        var period = Period(DateTime.UtcNow);
        var rows = await _db.AiUsages.AsNoTracking().Where(u => u.Period == period).ToListAsync(ct);
        return new AiUsageSummary(period, rows.Sum(r => r.Runs), rows.Sum(r => r.InputTokens), rows.Sum(r => r.OutputTokens),
            rows.Sum(r => r.EstimatedCost), m.MonthlyRunCap, m.MonthlyTokenCap, m.MonthlyCostCap);
    }

    public async Task<AiCapCheck> CheckCapsAsync(CancellationToken ct = default)
    {
        var u = await GetUsageAsync(ct);
        if (u.RunCap > 0 && u.Runs >= u.RunCap) return new AiCapCheck(false, "ai.err.capRuns");
        if (u.TokenCap > 0 && u.InputTokens + u.OutputTokens >= u.TokenCap) return new AiCapCheck(false, "ai.err.capTokens");
        if (u.CostCap > 0 && u.EstimatedCost >= u.CostCap) return new AiCapCheck(false, "ai.err.capCost");
        return new AiCapCheck(true, null);
    }

    public async Task<decimal> RecordUsageAsync(AiProviderKind provider, int inputTokens, int outputTokens, CancellationToken ct = default)
    {
        var m = await GetAsync(ct);
        inputTokens = Math.Max(0, inputTokens);
        outputTokens = Math.Max(0, outputTokens);
        var cost = Math.Round((inputTokens * m.InputCostPerMillionTokens + outputTokens * m.OutputCostPerMillionTokens) / 1_000_000m, 6);
        var period = Period(DateTime.UtcNow);

        for (var attempt = 0; attempt < 4; attempt++)
        {
            var row = await _db.AiUsages.FirstOrDefaultAsync(u => u.Period == period && u.Provider == provider, ct);
            if (row == null)
            {
                row = new AiUsage { Period = period, Provider = provider };
                _db.AiUsages.Add(row);
            }
            row.Runs += 1;
            row.InputTokens += inputTokens;
            row.OutputTokens += outputTokens;
            row.EstimatedCost += cost;
            row.UpdatedAt = DateTime.UtcNow;
            try
            {
                await _db.SaveChangesAsync(ct);
                return cost;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                // Concurrent first insert (unique index) or concurrency token clash: drop our tracked change and retry on fresh data.
                foreach (var e in _db.ChangeTracker.Entries<AiUsage>().ToList()) e.State = EntityState.Detached;
            }
        }
        return cost;
    }

    public static string Period(DateTime utc) => utc.ToString("yyyyMM", System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameText(string? a, string? b) =>
        string.Equals((a ?? "").Trim().TrimEnd('/'), (b ?? "").Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static void Normalize(AiSettingsModel m)
    {
        m.Temperature = Math.Clamp(m.Temperature, 0, 2);
        m.MaxTokens = Math.Clamp(m.MaxTokens, 1, 32000);
        m.TimeoutSeconds = Math.Clamp(m.TimeoutSeconds, 5, 120);
        m.MonthlyRunCap = Math.Max(0, m.MonthlyRunCap);
        m.MonthlyTokenCap = Math.Max(0, m.MonthlyTokenCap);
        m.MonthlyCostCap = Math.Max(0, m.MonthlyCostCap);
        m.InputCostPerMillionTokens = Math.Max(0, m.InputCostPerMillionTokens);
        m.OutputCostPerMillionTokens = Math.Max(0, m.OutputCostPerMillionTokens);
        if (!Enum.IsDefined(m.ActiveProvider)) m.ActiveProvider = AiProviderKind.Anthropic;
    }

    /// <summary>
    /// Admin supplied base URLs must be https and must not point at loopback / private / link-local IP literals
    /// (basic SSRF guard; host names are checked again by the provider client right before the call).
    /// </summary>
    public static bool IsSafeBaseUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;
        if (IPAddress.TryParse(uri.Host, out var ip))
        {
            var b = ip.GetAddressBytes();
            if (b.Length == 4)
            {
                if (b[0] == 10 || b[0] == 127 || b[0] == 0) return false;
                if (b[0] == 169 && b[1] == 254) return false;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
                if (b[0] == 192 && b[1] == 168) return false;
            }
            else if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal) return false;
        }
        return true;
    }
}
