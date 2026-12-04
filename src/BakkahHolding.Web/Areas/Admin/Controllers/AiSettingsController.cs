using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.Leads;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Ai;
using BakkahHolding.Web.ViewModels.Ai;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// Settings > AI. The admin picks a provider, model, base URL (Azure / custom), limits, per-feature switches and pastes API keys.
/// Keys are WRITE-ONLY: encrypted on save by IAiSettingsService, never rendered, never in audit details, never in a response.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Ai.Settings)]
public class AiSettingsController : Controller
{
    private static readonly AiFeature[] Features =
    {
        AiFeature.Summary, AiFeature.SuggestReply, AiFeature.NextBestAction, AiFeature.ScoreAssist, AiFeature.ExtractFields, AiFeature.Translate
    };

    private readonly IAiSettingsService _settings;
    private readonly IAiTextService _ai;
    private readonly IAiRunLog _runs;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;
    private readonly AiUserThrottle _throttle;

    public AiSettingsController(
        IAiSettingsService settings, IAiTextService ai, IAiRunLog runs, IAuditLogService audit, ILocalizer localizer, AiUserThrottle throttle)
    {
        _settings = settings;
        _ai = ai;
        _runs = runs;
        _audit = audit;
        _l = localizer;
        _throttle = throttle;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default) =>
        View(await BuildPageAsync(null, ct));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(AiSettingsForm form, CancellationToken ct = default)
    {
        var current = await _settings.GetAsync(ct);
        var inv = CultureInfo.InvariantCulture;

        double Number(string field, string? raw, double lo, double hi)
        {
            if (!double.TryParse((raw ?? "0").Trim(), NumberStyles.Float, inv, out var v) || v < lo || v > hi)
            {
                ModelState.AddModelError(field, _l.Get("ai.ui.err.number", lo.ToString("0.##", inv), hi.ToString("0.##", inv)));
                return lo;
            }
            return v;
        }

        var temperature = Number(nameof(form.Temperature), form.Temperature, 0, 2);
        var costCap = Number(nameof(form.MonthlyCostCap), form.MonthlyCostCap, 0, 1_000_000_000);
        var priceIn = Number(nameof(form.InputCostPerMillionTokens), form.InputCostPerMillionTokens, 0, 1_000_000);
        var priceOut = Number(nameof(form.OutputCostPerMillionTokens), form.OutputCostPerMillionTokens, 0, 1_000_000);
        Number(nameof(form.MaxTokens), form.MaxTokens.ToString(inv), 1, 32000);
        Number(nameof(form.TimeoutSeconds), form.TimeoutSeconds.ToString(inv), 5, 120);
        Number(nameof(form.MonthlyRunCap), form.MonthlyRunCap.ToString(inv), 0, int.MaxValue);
        Number(nameof(form.MonthlyTokenCap), form.MonthlyTokenCap.ToString(inv), 0, long.MaxValue);

        // Providers: only known kinds, one block each; a kind that was not posted keeps its stored values.
        var postedProviders = form.Providers
            .Where(p => Enum.IsDefined(p.Kind))
            .GroupBy(p => p.Kind)
            .ToDictionary(g => g.Key, g => g.First());

        var providers = new Dictionary<AiProviderKind, AiProviderConfig>();
        var newKeys = new Dictionary<AiProviderKind, string?>();
        var clearKeys = new List<AiProviderKind>();
        for (var i = 0; i < form.Providers.Count; i++)
        {
            var p = form.Providers[i];
            if (!Enum.IsDefined(p.Kind) || postedProviders[p.Kind] != p) continue;

            var baseUrl = Blank(p.BaseUrl);
            if (baseUrl != null && !AiSettingsService.IsSafeBaseUrl(baseUrl))
                ModelState.AddModelError($"Providers[{i}].BaseUrl", _l["ai.err.baseUrl"]);

            var key = (p.NewApiKey ?? string.Empty).Trim();
            if (key.Length > 0)
            {
                if (key.Length < 8 || key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
                    ModelState.AddModelError($"Providers[{i}].NewApiKey", _l["ai.ui.err.keyFormat"]);
                else newKeys[p.Kind] = key;
            }
            else if (p.ClearKey) clearKeys.Add(p.Kind);

            providers[p.Kind] = new AiProviderConfig
            {
                Model = Blank(p.Model),
                BaseUrl = baseUrl,
                ApiVersion = Blank(p.ApiVersion),
                Deployment = Blank(p.Deployment)
            };
        }
        foreach (var kind in Enum.GetValues<AiProviderKind>())
            if (!providers.ContainsKey(kind) && current.Providers.TryGetValue(kind, out var existing))
                providers[kind] = new AiProviderConfig { Model = existing.Model, BaseUrl = existing.BaseUrl, ApiVersion = existing.ApiVersion, Deployment = existing.Deployment };

        if (!Enum.IsDefined(form.ActiveProvider)) ModelState.AddModelError(nameof(form.ActiveProvider), _l["ai.ui.err.provider"]);

        if (!ModelState.IsValid)
        {
            foreach (var p in form.Providers) p.NewApiKey = null; // never echo a key
            return View("Index", await BuildPageAsync(form, ct));
        }

        var featureMap = Features.ToDictionary(f => f, f => form.Features.Any(x => x.Feature == f && x.Enabled));
        var model = new AiSettingsModel
        {
            Enabled = form.Enabled,
            ActiveProvider = form.ActiveProvider,
            Providers = providers,
            Temperature = temperature,
            MaxTokens = form.MaxTokens,
            TimeoutSeconds = form.TimeoutSeconds,
            Features = featureMap,
            MaskPii = form.MaskPii,
            StorePrompts = form.StorePrompts,
            MonthlyRunCap = form.MonthlyRunCap,
            MonthlyTokenCap = form.MonthlyTokenCap,
            MonthlyCostCap = (decimal)costCap,
            InputCostPerMillionTokens = (decimal)priceIn,
            OutputCostPerMillionTokens = (decimal)priceOut
        };

        try
        {
            await _settings.SaveAsync(new AiSettingsSave { Settings = model, NewApiKeys = newKeys, ClearKeysFor = clearKeys }, this.CurrentUserId(), ct);
        }
        catch (ArgumentException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message.StartsWith("ai.err.", StringComparison.Ordinal) ? _l[ex.Message] : _l["ai.ui.err.invalid"]);
            foreach (var p in form.Providers) p.NewApiKey = null;
            return View("Index", await BuildPageAsync(form, ct));
        }

        // The audit entry says WHAT changed, never a key or any part of one.
        await _audit.LogAsync("AiSettingsUpdated", "Setting", "ai", "AI settings updated", new
        {
            enabled = model.Enabled,
            activeProvider = model.ActiveProvider.ToString(),
            model = providers.TryGetValue(model.ActiveProvider, out var activeCfg) ? activeCfg.Model : null,
            keysReplaced = newKeys.Keys.Select(k => k.ToString()).ToArray(),
            keysRemoved = clearKeys.Select(k => k.ToString()).ToArray(),
            features = featureMap.Where(f => f.Value).Select(f => f.Key.ToString()).ToArray(),
            maskPii = model.MaskPii,
            storePrompts = model.StorePrompts,
            caps = new { model.MonthlyRunCap, model.MonthlyTokenCap, model.MonthlyCostCap }
        });

        TempData["AiSuccess"] = "shared.saved";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>JSON: tests the SAVED key of the chosen (or active) provider with a tiny fixed prompt. Costs one run.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TestConnection([FromForm] string? provider, CancellationToken ct = default)
    {
        var userId = this.CurrentUserId();
        if (!_throttle.TryAcquire(userId))
            return StatusCode(StatusCodes.Status429TooManyRequests, new { ok = false, message = _l["ai.ui.err.tooMany"] });

        AiProviderKind? kind = null;
        if (!string.IsNullOrWhiteSpace(provider))
        {
            if (!Enum.TryParse<AiProviderKind>(provider, true, out var parsed) || !Enum.IsDefined(parsed) || provider.All(char.IsDigit))
                return BadRequest(new { ok = false, message = _l["ai.ui.err.provider"] });
            kind = parsed;
        }

        var result = await _ai.TestConnectionAsync(kind, userId, ct);
        await _audit.LogAsync("AiConnectionTested", "Setting", "ai", result.Success ? "AI connection test passed" : "AI connection test failed",
            new { provider = (kind ?? (await _settings.GetAsync(ct)).ActiveProvider).ToString(), success = result.Success, code = result.ErrorCode });

        string message;
        if (result.Success) message = _l.Get("ai.ui.test.ok", result.DurationMs);
        else
        {
            var key = "ai.ui.test.fail." + (result.ErrorCode ?? "generic");
            message = _l.Exists(key) ? _l[key] : _l["ai.ui.test.fail.generic"];
        }
        return Json(new { ok = result.Success, message, durationMs = result.DurationMs, model = result.Model });
    }

    /// <summary>AiRun log: who, feature, provider, tokens, cost, status. Prompt / response only appear when "store prompts" was on.</summary>
    [HttpGet]
    public async Task<IActionResult> Runs(AiRunsFilter filter, CancellationToken ct = default)
    {
        filter ??= new AiRunsFilter();
        var page = await _runs.SearchAsync(new AiRunQuery
        {
            Feature = filter.Feature,
            Status = filter.Status,
            Provider = filter.Provider,
            UserText = filter.User,
            FromUtc = filter.From?.Date,
            ToUtc = filter.To?.Date.AddDays(1),
            Page = filter.Page
        }, ct);
        return View(new AiRunsPage { Filter = filter, Result = page });
    }

    // ------------------------------------------------------------------------------------------------

    private async Task<AiSettingsPage> BuildPageAsync(AiSettingsForm? posted, CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        var inv = CultureInfo.InvariantCulture;

        var form = posted ?? new AiSettingsForm
        {
            Enabled = s.Enabled,
            ActiveProvider = s.ActiveProvider,
            Temperature = s.Temperature.ToString("0.##", inv),
            MaxTokens = s.MaxTokens,
            TimeoutSeconds = s.TimeoutSeconds,
            MaskPii = s.MaskPii,
            StorePrompts = s.StorePrompts,
            MonthlyRunCap = s.MonthlyRunCap,
            MonthlyTokenCap = s.MonthlyTokenCap,
            MonthlyCostCap = s.MonthlyCostCap.ToString("0.##", inv),
            InputCostPerMillionTokens = s.InputCostPerMillionTokens.ToString("0.####", inv),
            OutputCostPerMillionTokens = s.OutputCostPerMillionTokens.ToString("0.####", inv)
        };

        if (posted == null)
        {
            foreach (var kind in Enum.GetValues<AiProviderKind>())
            {
                s.Providers.TryGetValue(kind, out var c);
                form.Providers.Add(new AiProviderForm { Kind = kind, Model = c?.Model, BaseUrl = c?.BaseUrl, ApiVersion = c?.ApiVersion, Deployment = c?.Deployment });
            }
            foreach (var f in Features)
                form.Features.Add(new AiFeatureForm { Feature = f, Enabled = s.Features.TryGetValue(f, out var on) && on });
        }
        else
        {
            // A posted form that lost rows (tampered or partial) is completed so the view can index every provider and feature.
            foreach (var kind in Enum.GetValues<AiProviderKind>())
                if (form.Providers.All(p => p.Kind != kind)) form.Providers.Add(new AiProviderForm { Kind = kind });
            foreach (var f in Features)
                if (form.Features.All(x => x.Feature != f)) form.Features.Add(new AiFeatureForm { Feature = f });
            form.Providers = form.Providers.Where(p => Enum.IsDefined(p.Kind)).GroupBy(p => p.Kind).Select(g => g.First()).OrderBy(p => (int)p.Kind).ToList();
            form.Features = form.Features.Where(x => Features.Contains(x.Feature)).GroupBy(x => x.Feature).Select(g => g.First()).OrderBy(x => (int)x.Feature).ToList();
        }

        var hasKey = Enum.GetValues<AiProviderKind>().ToDictionary(k => k, k => s.Providers.TryGetValue(k, out var c) && c.HasApiKey);
        var usage = await _settings.GetUsageAsync(ct);
        var ready = await _settings.GetActiveConnectionAsync(ct) != null;
        return new AiSettingsPage { Form = form, HasKey = hasKey, Usage = usage, Ready = ready };
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
