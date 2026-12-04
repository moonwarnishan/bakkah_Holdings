using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.Services.Ai;

/// <summary>
/// Treats model output as untrusted too: control characters stripped, length capped, links the data never contained removed, structured
/// answers parsed with a strict whitelist (unknown fields dropped, strings capped, numbers bounded). Output is HTML-encoded when rendered
/// (the views and ai-assist.js only use encoded text / textContent).
/// </summary>
public static class AiOutput
{
    public const int MaxTextChars = 4000;

    private static readonly Regex Control = new(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F\u0080-\u009F‪-‮⁦-⁩﻿]", RegexOptions.Compiled);
    private static readonly Regex UrlRx = new(@"(?:https?://|www\.)[^\s<>""')\]]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex HtmlTag = new(@"<\s*/?\s*(script|style|iframe|object|embed|img|svg|link|meta|form|a)\b[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EmailLike = new(@"^[^@\s]{1,64}@[^@\s]{1,190}\.[A-Za-z]{2,}$", RegexOptions.Compiled);

    /// <summary>Clean free text. <paramref name="source"/> is the text given to the model: only links found in it survive.</summary>
    public static string CleanText(string? text, string? source = null, int max = MaxTextChars, IReadOnlyCollection<string>? allowedHosts = null)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var t = Control.Replace(text.Replace("\r\n", "\n").Replace('\r', '\n'), string.Empty);
        t = HtmlTag.Replace(t, string.Empty);
        // With an allow-list (customer-facing drafts) ONLY links on those hosts survive; the untrusted lead text is never the source.
        t = UrlRx.Replace(t, m => allowedHosts != null
            ? (HostAllowed(m.Value, allowedHosts) ? m.Value : "[link removed]")
            : source != null && source.Contains(m.Value, StringComparison.OrdinalIgnoreCase) ? m.Value : "[link removed]");
        t = Regex.Replace(t, @"[ \t]{2,}", " ");
        t = Regex.Replace(t, @"\n{3,}", "\n\n").Trim();
        return t.Length <= max ? t : t[..max].TrimEnd() + "...";
    }

    private static bool HostAllowed(string url, IReadOnlyCollection<string> allowedHosts)
    {
        var candidate = url.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + url : url;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo)) return false;
        var host = uri.Host.ToLowerInvariant();
        return allowedHosts.Any(a => host == a || host.EndsWith("." + a, StringComparison.Ordinal));
    }

    /// <summary>True when the text still contains a link (reviewers get a visible warning for those drafts).</summary>
    public static bool ContainsLink(string? text) => !string.IsNullOrEmpty(text) && (UrlRx.IsMatch(text) || text.Contains("[link removed]", StringComparison.Ordinal));

    /// <summary>Finds the JSON object in the answer (tolerates code fences and chatter) or null.</summary>
    public static JsonDocument? ParseObject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            var doc = JsonDocument.Parse(text.AsSpan(start, end - start + 1).ToString(), new JsonDocumentOptions { MaxDepth = 8 });
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
            return null;
        }
        catch (JsonException) { return null; }
    }

    public static string? Str(JsonElement obj, string name, int max)
    {
        if (!obj.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String) return null;
        var s = Control.Replace(e.GetString() ?? string.Empty, " ").Trim();
        if (s.Length == 0 || s.Equals("null", StringComparison.OrdinalIgnoreCase)) return null;
        return s.Length <= max ? s : s[..max];
    }

    public static decimal? Money(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var e)) return null;
        decimal v;
        if (e.ValueKind == JsonValueKind.Number) { if (!e.TryGetDecimal(out v)) return null; }
        else if (e.ValueKind == JsonValueKind.String)
        {
            var text = (e.GetString() ?? string.Empty).Trim();
            if (text.StartsWith('-')) return null;
            var raw = new string(text.Where(c => char.IsAsciiDigit(c) || c == '.').ToArray());
            if (!decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v)) return null;
        }
        else return null;
        if (v >= 0m && v < 100_000_000_000m) return v;
        return null;
    }

    private static TEnum? ParseEnum<TEnum>(string? raw) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        // Names only: a bare number is not accepted, so the model cannot pick values outside the documented set by index.
        if (raw.All(char.IsDigit)) return null;
        return Enum.TryParse<TEnum>(raw.Trim(), ignoreCase: true, out var v) && Enum.IsDefined(v) ? v : null;
    }

    private static readonly LeadInterestType[] ExtractableInterests =
    {
        LeadInterestType.BuyProperty, LeadInterestType.RentProperty, LeadInterestType.Project,
        LeadInterestType.Service, LeadInterestType.Consultation, LeadInterestType.General
    };

    /// <summary>Strict parse of the score answer; null when it does not match the schema.</summary>
    public static (int Score, LeadTemperature? Temperature, string? Reason)? ParseScore(string? text)
    {
        using var doc = ParseObject(text);
        if (doc == null) return null;
        var root = doc.RootElement;
        if (!root.TryGetProperty("score", out var s)) return null;
        double d;
        if (s.ValueKind == JsonValueKind.Number) d = s.GetDouble();
        else if (s.ValueKind == JsonValueKind.String && double.TryParse(s.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) d = parsed;
        else return null;
        if (double.IsNaN(d) || double.IsInfinity(d)) return null;
        var score = (int)Math.Clamp(Math.Round(d), 0, 100);
        var temp = ParseEnum<LeadTemperature>(Str(root, "temperature", 10));
        return (score, temp, Str(root, "reason", 300));
    }

    /// <summary>Strict parse of the extraction answer. <paramref name="unmask"/> restores [PHONE_n] / [EMAIL_n] tokens issued for this call.</summary>
    public static AiExtractedLead? ParseExtract(string? text, Func<string, string> unmask)
    {
        using var doc = ParseObject(text);
        if (doc == null) return null;
        var r = doc.RootElement;

        var phoneRaw = Str(r, "phone", 60);
        var emailRaw = Str(r, "email", 256);
        var phone = phoneRaw == null ? null : new string(unmask(phoneRaw).Where(c => char.IsDigit(c) || c is '+' or ' ' or '-' or '(' or ')').ToArray()).Trim();
        if (string.IsNullOrEmpty(phone) || LeadNormalizer.NormalizePhone(phone) == null) phone = null;
        var email = emailRaw == null ? null : unmask(emailRaw).Trim();
        if (email == null || !EmailLike.IsMatch(email) || LeadNormalizer.NormalizeEmail(email) == null) email = null;

        var interest = ParseEnum<LeadInterestType>(Str(r, "interestType", 30));
        if (interest.HasValue && !ExtractableInterests.Contains(interest.Value)) interest = null;

        var lang = Str(r, "language", 5)?.ToLowerInvariant();
        if (lang != "en" && lang != "bn") lang = null;

        var min = Money(r, "budgetMin");
        var max = Money(r, "budgetMax");
        if (min.HasValue && max.HasValue && min > max) (min, max) = (max, min);

        string? Clean(string? s, int cap) => s == null ? null : CleanText(unmask(s), null, cap).NullIfEmpty();

        return new AiExtractedLead(true, Clean(Str(r, "name", 200), 200), phone, email, Clean(Str(r, "message", 1500), 1500),
            interest, Clean(Str(r, "preferredArea", 200), 200), min, max, lang, null, null);
    }

    private static string? NullIfEmpty(this string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
