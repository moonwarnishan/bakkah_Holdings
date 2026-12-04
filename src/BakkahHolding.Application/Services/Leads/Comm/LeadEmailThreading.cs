using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace BakkahHolding.Application.Services.Leads;

/// <summary>
/// How a lead email conversation is recognised: every email sent from a lead gets a Message-ID of the form
/// <c>bhl-lead-{leadId}-{random}@{our domain}</c> and a <c>[Ref #L{leadId}]</c> subject tag. Mail clients copy the Message-ID
/// into In-Reply-To / References and keep the subject, so either one identifies the lead an incoming email answers.
/// (LM4. The contact threading of the legacy inbox is untouched.)
/// </summary>
public static class LeadEmailThreading
{
    private static readonly Regex MessageIdPattern = new(@"bhl-lead-(\d+)-", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SubjectPattern = new(@"\[Ref #L(\d+)\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string SubjectTag(int leadId) => $"[Ref #L{leadId}]";

    /// <summary>Message-ID without angle brackets (MimeKit adds them).</summary>
    public static string NewMessageId(int leadId, string? fromEmail)
    {
        var domain = "localhost";
        if (!string.IsNullOrWhiteSpace(fromEmail))
        {
            var at = fromEmail.LastIndexOf('@');
            if (at >= 0 && at < fromEmail.Length - 1)
            {
                var d = new string(fromEmail[(at + 1)..].Where(c => char.IsLetterOrDigit(c) || c is '.' or '-').ToArray());
                if (d.Length > 0) domain = d;
            }
        }
        return $"bhl-lead-{leadId}-{Guid.NewGuid():N}@{domain}";
    }

    public static int? FindLeadId(IEnumerable<string?> referencedMessageIds, string? subject)
    {
        foreach (var id in referencedMessageIds)
        {
            if (string.IsNullOrEmpty(id)) continue;
            var m = MessageIdPattern.Match(id);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var leadId)) return leadId;
        }

        if (!string.IsNullOrEmpty(subject))
        {
            var m = SubjectPattern.Match(subject);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var leadId)) return leadId;
        }

        return null;
    }

    /// <summary>Adds the subject tag once and removes line breaks (no header injection).</summary>
    public static string TaggedSubject(string subject, int leadId)
    {
        var clean = LeadEmailHtml.SingleLine(subject, 250);
        var tag = SubjectTag(leadId);
        return clean.Contains(tag, StringComparison.OrdinalIgnoreCase) ? clean : $"{clean} {tag}";
    }
}

/// <summary>
/// Cheap pre-check used by the IMAP poller so it only downloads message bodies that can belong to a lead.
/// Implemented by the same class as ILeadCommunicationService (LM4).
/// </summary>
public interface ILeadInboundProbe
{
    Task<bool> IsInboundCandidateAsync(string fromEmail, string? subject, string? messageId,
        IReadOnlyList<string> inReplyToOrReferences, CancellationToken ct = default);
}

/// <summary>
/// Email body helpers for the lead composer. The composer is plain text; we convert to HTML ourselves (encoding everything),
/// and any HTML that arrives from elsewhere (templates, other callers) is reduced to a small allow-list with no attributes
/// except a vetted link target.
/// </summary>
public static class LeadEmailHtml
{
    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "b", "strong", "i", "em", "u", "ul", "ol", "li", "div", "span", "h1", "h2", "h3", "h4", "blockquote", "a", "hr"
    };

    private static readonly Regex TagPattern = new(@"<(/?)([a-zA-Z][a-zA-Z0-9]*)\b([^>]*)>", RegexOptions.Compiled);
    private static readonly Regex DroppedBlocks = new(@"<(script|style|iframe|object|embed|svg|math|template|head|title)\b[\s\S]*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Comments = new(@"<!--[\s\S]*?-->", RegexOptions.Compiled);
    private static readonly Regex HrefPattern = new("\\bhref\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)')", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string FromPlainText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        var sb = new StringBuilder();
        foreach (var para in Regex.Split(normalized, @"\n{2,}"))
        {
            sb.Append("<p>").Append(WebUtility.HtmlEncode(para).Replace("\n", "<br>")).Append("</p>");
        }
        return sb.ToString();
    }

    public static string Sanitize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        var input = Comments.Replace(DroppedBlocks.Replace(html, string.Empty), string.Empty);
        var sb = new StringBuilder(input.Length);
        var last = 0;
        foreach (Match m in TagPattern.Matches(input))
        {
            AppendText(sb, input[last..m.Index]);
            last = m.Index + m.Length;

            var closing = m.Groups[1].Value == "/";
            var name = m.Groups[2].Value.ToLowerInvariant();
            if (!AllowedTags.Contains(name)) continue;

            if (closing) { sb.Append("</").Append(name).Append('>'); continue; }
            if (name == "a")
            {
                var href = HrefPattern.Match(m.Groups[3].Value);
                var raw = href.Success ? WebUtility.HtmlDecode(href.Groups[1].Success ? href.Groups[1].Value : href.Groups[2].Value) : null;
                if (raw != null && IsSafeLink(raw))
                    sb.Append("<a href=\"").Append(WebUtility.HtmlEncode(raw)).Append("\" rel=\"noopener noreferrer\">");
                else
                    sb.Append("<a>");
                continue;
            }
            sb.Append('<').Append(name).Append('>');
        }
        AppendText(sb, input[last..]);
        return sb.ToString();
    }

    private static void AppendText(StringBuilder sb, string text) => sb.Append(text.Replace("<", "&lt;").Replace(">", "&gt;"));

    private static bool IsSafeLink(string raw)
    {
        if (raw.Length > 2000 || raw.Any(char.IsControl)) return false;
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeMailto);
    }

    /// <summary>Readable plain text of an HTML fragment (composer prefill, timeline excerpt).</summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        var t = Comments.Replace(DroppedBlocks.Replace(html, string.Empty), string.Empty);
        t = Regex.Replace(t, @"</p>", "\n\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"<br\s*/?>|</div>|</li>|</h[1-4]>|</blockquote>", "\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, "<[^>]+>", string.Empty);
        t = WebUtility.HtmlDecode(t);
        t = Regex.Replace(t, @"[ \t]+\n", "\n");
        return Regex.Replace(t, @"\n{3,}", "\n\n").Trim();
    }

    /// <summary>Keeps a CRLF-free single line (subjects, names put in headers).</summary>
    public static string SingleLine(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var clean = new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return clean.Length <= max ? clean : clean[..max];
    }
}

public sealed record LeadPickOption(int Id, string NameEn, string? NameBn);

/// <summary>Read-only pick lists for the LM4 admin screens (projects, services, property titles, email templates, user names).</summary>
public interface ILeadCommLookupService
{
    Task<IReadOnlyList<LeadPickOption>> GetProjectOptionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LeadPickOption>> GetServiceOptionsAsync(CancellationToken ct = default);
    Task<IReadOnlyDictionary<int, string>> GetPropertyTitlesAsync(IEnumerable<int> ids, CancellationToken ct = default);
    /// <summary>Active email templates (id, name).</summary>
    Task<IReadOnlyList<LeadPickOption>> GetEmailTemplatesAsync(CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, string>> GetUserNamesAsync(IEnumerable<string> userIds, CancellationToken ct = default);
}
