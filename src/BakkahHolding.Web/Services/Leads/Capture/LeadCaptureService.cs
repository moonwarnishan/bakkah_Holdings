using Microsoft.AspNetCore.WebUtilities;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.Services.Leads.Capture;

/// <summary>What a public (or staff) form hands to <see cref="ILeadCaptureService"/>. Source and form key are fixed by the endpoint, never read from the post.</summary>
public sealed class LeadCaptureInput
{
    public required string SourceCode { get; init; }
    public required string FormKey { get; init; }
    public LeadInterestType Interest { get; init; } = LeadInterestType.Unknown;
    public string? Name { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public string? Message { get; init; }
    public int? PropertyId { get; init; }
    public int? ProjectId { get; init; }
    public int? ServiceItemId { get; init; }
    /// <summary>The visitor ticked the consent box.</summary>
    public bool ConsentPosted { get; init; }
    public bool MarketingConsent { get; init; }
    /// <summary>Signed-in customer (links the lead to the account).</summary>
    public string? UserId { get; init; }
    public int? LegacyContactId { get; init; }
    /// <summary>Evidence text when consent was given another way (for example a double opt-in newsletter). Overrides the configured form text.</summary>
    public string? ConsentTextOverride { get; init; }
}

/// <summary>Web side of lead capture: consent rule, request facts (IP, user agent, UTM) and the call to ILeadService.</summary>
public interface ILeadCaptureService
{
    /// <summary>Null when the post may continue; otherwise the localizer key to show (leads.err.consentRequired).</summary>
    Task<string?> CheckConsentAsync(bool consentPosted, CancellationToken ct = default);

    /// <summary>Create-or-merge. Never throws: failures come back as a Rejected result so the caller's main action is never lost.</summary>
    Task<LeadSubmitResult> CaptureAsync(HttpContext http, LeadCaptureInput input, CancellationToken ct = default);
}

public sealed class LeadCaptureService : ILeadCaptureService
{
    public const string UtmCookie = "bk_utm";

    private readonly ILeadService _leads;
    private readonly ILeadSettingsService _settings;
    private readonly ILocalizer _l;
    private readonly ILogger<LeadCaptureService> _log;

    public LeadCaptureService(ILeadService leads, ILeadSettingsService settings, ILocalizer l, ILogger<LeadCaptureService> log)
    {
        _leads = leads;
        _settings = settings;
        _l = l;
        _log = log;
    }

    public async Task<string?> CheckConsentAsync(bool consentPosted, CancellationToken ct = default)
    {
        var s = await _settings.GetAsync(ct);
        return s.RequireConsent && !consentPosted ? "leads.err.consentRequired" : null;
    }

    public async Task<LeadSubmitResult> CaptureAsync(HttpContext http, LeadCaptureInput input, CancellationToken ct = default)
    {
        try
        {
            var s = await _settings.GetAsync(ct);
            var lang = _l.IsBangla ? "bn" : "en";
            var consentText = input.ConsentTextOverride
                ?? (_l.IsBangla && !string.IsNullOrWhiteSpace(s.ConsentTextBn) ? s.ConsentTextBn : s.ConsentTextEn);

            var utm = ReadUtm(http);

            var submission = new LeadSubmission
            {
                Name = input.Name,
                Phone = input.Phone,
                Email = input.Email,
                Message = input.Message,
                SourceCode = input.SourceCode,
                FormKey = input.FormKey,
                InterestType = input.Interest,
                PropertyId = input.PropertyId,
                ProjectId = input.ProjectId,
                ServiceItemId = input.ServiceItemId,
                PreferredLanguage = lang,
                UtmSource = Form(http, "utm_source") ?? utm.GetValueOrDefault("s"),
                UtmMedium = Form(http, "utm_medium") ?? utm.GetValueOrDefault("m"),
                UtmCampaign = Form(http, "utm_campaign") ?? utm.GetValueOrDefault("c"),
                UtmTerm = Form(http, "utm_term") ?? utm.GetValueOrDefault("t"),
                UtmContent = Form(http, "utm_content") ?? utm.GetValueOrDefault("n"),
                LandingPage = Form(http, "landing_page") ?? utm.GetValueOrDefault("lp") ?? http.Request.Headers.Referer.ToString(),
                Referrer = Form(http, "referrer") ?? utm.GetValueOrDefault("rf"),
                IpAddress = http.Connection.RemoteIpAddress?.ToString(),
                UserAgent = http.Request.Headers.UserAgent.ToString(),
                UserId = input.UserId,
                ConsentGiven = input.ConsentPosted,
                ConsentText = input.ConsentPosted ? consentText : null,
                ConsentTextVersion = s.ConsentVersion,
                MarketingConsent = input.ConsentPosted && input.MarketingConsent,
                LegacyContactId = input.LegacyContactId
            };
            return await _leads.CreateOrMergeAsync(submission, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Type only: the exception text can contain submitted personal data.
            _log.LogError("Lead capture failed: {Type}", ex.GetType().Name);
            return LeadSubmitResult.Rejected("leads.err.saveConflict");
        }
    }

    private static string? Form(HttpContext http, string name)
    {
        if (!http.Request.HasFormContentType) return null;
        var v = http.Request.Form[name].ToString();
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    /// <summary>First-touch campaign data stored by leads-capture.js in the bk_utm cookie (a url-encoded key=value list).</summary>
    private static Dictionary<string, string> ReadUtm(HttpContext http)
    {
        var result = new Dictionary<string, string>();
        if (!http.Request.Cookies.TryGetValue(UtmCookie, out var raw) || string.IsNullOrWhiteSpace(raw) || raw.Length > 2000) return result;
        try
        {
            foreach (var kv in QueryHelpers.ParseQuery(raw))
            {
                var v = kv.Value.ToString();
                if (!string.IsNullOrWhiteSpace(v)) result[kv.Key] = v;
            }
        }
        catch (ArgumentException) { /* malformed cookie: ignore */ }
        return result;
    }
}
