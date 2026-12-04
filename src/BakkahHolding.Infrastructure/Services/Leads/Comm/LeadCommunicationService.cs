using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// Lead communication (LM4): email from templates (threaded Message-ID, logged to the timeline), manual click-to-chat / click-to-call
/// links (they only build links; the user logs what happened), and attaching IMAP replies to the right lead.
/// </summary>
public sealed class LeadCommunicationService : ILeadCommunicationService, ILeadInboundProbe
{
    private const int MaxBodyChars = 20_000;
    private const int MaxWhatsAppTextChars = 500;
    private static readonly Regex Placeholder = new(@"\{\{\s*([A-Za-z]+)\s*\}\}", RegexOptions.Compiled);

    private readonly ApplicationDbContext _db;
    private readonly IEmailService _email;
    private readonly ILeadActivityService _activity;
    private readonly ILeadNotificationService _notify;
    private readonly IAuditLogService _audit;
    private readonly ISiteSettings _site;
    private readonly IMemoryCache _cache;

    public LeadCommunicationService(ApplicationDbContext db, IEmailService email, ILeadActivityService activity,
        ILeadNotificationService notify, IAuditLogService audit, ISiteSettings site, IMemoryCache cache)
    {
        _db = db;
        _email = email;
        _activity = activity;
        _notify = notify;
        _audit = audit;
        _site = site;
        _cache = cache;
    }

    // ---------------------------------------------------------------------------------------------
    // Outbound email
    // ---------------------------------------------------------------------------------------------

    public async Task<LeadResult> SendEmailAsync(LeadEmailRequest request, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Where(l => l.Id == request.LeadId)
            .Select(l => new { l.Id, l.ReferenceNo, l.Email, l.AnonymizedAt })
            .FirstOrDefaultAsync(ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");

        var to = lead.AnonymizedAt == null ? LeadNormalizer.NormalizeEmail(lead.Email) : null;
        if (to == null) return LeadResult.Fail("leads.comm.err.noEmail");

        var subject = LeadEmailHtml.SingleLine(request.Subject, 250);
        if (subject.Length == 0) return LeadResult.Fail("leads.comm.err.subjectRequired");

        var html = LeadEmailHtml.Sanitize(request.BodyHtml);
        var plain = LeadEmailHtml.ToPlainText(html);
        if (plain.Length == 0) return LeadResult.Fail("leads.comm.err.bodyRequired");
        if (html.Length > MaxBodyChars) return LeadResult.Fail("leads.comm.err.bodyTooLong");

        if (!await _email.IsSmtpConfiguredAsync()) return LeadResult.Fail("leads.comm.err.smtpOff");

        var from = await _email.GetFromEmailAsync();
        var messageId = LeadEmailThreading.NewMessageId(lead.Id, from);
        var tagged = LeadEmailThreading.TaggedSubject(subject, lead.Id);

        // Thread under the previous message of this conversation, when there is one.
        var previous = await _db.LeadActivities.AsNoTracking()
            .Where(a => a.LeadId == lead.Id && a.MessageId != null && (a.Type == LeadActivityType.Email || a.Type == LeadActivityType.EmailInbound))
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Select(a => a.MessageId).FirstOrDefaultAsync(ct);
        IReadOnlyList<string>? references = string.IsNullOrWhiteSpace(previous) ? null : new[] { previous.Trim('<', '>') };

        var sent = await _email.SendThreadedEmailAsync(to, tagged, html, messageId, references);
        if (!sent) return LeadResult.Fail("leads.comm.err.sendFailed");

        await _activity.AddAsync(new LeadActivityRequest
        {
            LeadId = lead.Id,
            Type = LeadActivityType.Email,
            Direction = LeadActivityDirection.Outbound,
            Title = subject,
            Body = plain.Length > 4000 ? plain[..4000] : plain,
            MessageId = messageId,
            DataJson = JsonSerializer.Serialize(new { templateId = request.EmailTemplateId }),
            ActorUserId = actorUserId
        }, true, ct);

        await _audit.LogAsync("SendEmail", nameof(Lead), lead.Id.ToString(), $"Email sent from lead {lead.ReferenceNo}");
        return LeadResult.Ok(lead.Id);
    }

    public async Task<(string Subject, string BodyHtml)?> RenderTemplateAsync(int emailTemplateId, int leadId, LeadScope scope, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Include(l => l.Property).Include(l => l.Project).Include(l => l.ServiceItem)
            .FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return null;

        var template = await _db.EmailTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == emailTemplateId && t.IsActive, ct);
        if (template == null) return null;

        var bn = string.Equals(lead.PreferredLanguage, "bn", StringComparison.OrdinalIgnoreCase);
        var subjectSource = bn && !string.IsNullOrWhiteSpace(template.SubjectBn) ? template.SubjectBn! : template.Subject;
        var bodySource = bn && !string.IsNullOrWhiteSpace(template.BodyBn) ? template.BodyBn! : template.Body;

        string? ownerName = null;
        if (lead.OwnerUserId != null)
        {
            ownerName = await _db.Users.AsNoTracking().Where(u => u.Id == lead.OwnerUserId)
                .Select(u => (u.FirstName + " " + u.LastName).Trim()).FirstOrDefaultAsync(ct);
        }

        var name = lead.AnonymizedAt != null ? string.Empty : lead.Name;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = name,
            ["FirstName"] = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty,
            ["Reference"] = lead.ReferenceNo,
            ["Property"] = lead.Property == null ? string.Empty : (bn && !string.IsNullOrWhiteSpace(lead.Property.TitleBn) ? lead.Property.TitleBn! : lead.Property.Title),
            ["Project"] = lead.Project == null ? string.Empty : (bn && !string.IsNullOrWhiteSpace(lead.Project.TitleBn) ? lead.Project.TitleBn! : lead.Project.Title),
            ["Service"] = lead.ServiceItem == null ? string.Empty : (bn && !string.IsNullOrWhiteSpace(lead.ServiceItem.NameBn) ? lead.ServiceItem.NameBn! : lead.ServiceItem.NameEn),
            ["Owner"] = ownerName ?? string.Empty,
            ["Company"] = _site.Current.SiteName(bn ? "bn" : "en")
        };

        // Subject is plain text (values inserted as is, control characters removed); the body is HTML (values encoded).
        var subject = LeadEmailHtml.SingleLine(Placeholder.Replace(subjectSource, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : string.Empty), 250);
        var body = Placeholder.Replace(bodySource, m => values.TryGetValue(m.Groups[1].Value, out var v) ? WebUtility.HtmlEncode(v) : string.Empty);
        return (subject, LeadEmailHtml.Sanitize(body));
    }

    // ---------------------------------------------------------------------------------------------
    // Click-to-chat / click-to-call (links only)
    // ---------------------------------------------------------------------------------------------

    public string? BuildWhatsAppLink(Lead lead, string? prefilledText = null)
    {
        var digits = PhoneDigits(lead);
        if (digits == null) return null;

        var link = "https://wa.me/" + digits;
        if (!string.IsNullOrWhiteSpace(prefilledText))
        {
            var clean = new string(prefilledText.Where(c => !char.IsControl(c) || c is '\n').ToArray()).Trim();
            if (clean.Length > MaxWhatsAppTextChars) clean = clean[..MaxWhatsAppTextChars];
            if (clean.Length > 0) link += "?text=" + Uri.EscapeDataString(clean);
        }
        return link;
    }

    public string? BuildTelLink(Lead lead)
    {
        var digits = PhoneDigits(lead);
        return digits == null ? null : "tel:+" + digits;
    }

    private static string? PhoneDigits(Lead lead)
    {
        if (lead.AnonymizedAt != null) return null;
        var digits = lead.NormalizedPhone ?? LeadNormalizer.NormalizePhone(lead.Phone);
        // Defensive: only digits ever reach a URL.
        return !string.IsNullOrEmpty(digits) && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    // ---------------------------------------------------------------------------------------------
    // Inbound (IMAP)
    // ---------------------------------------------------------------------------------------------

    public async Task<int?> AttachInboundEmailAsync(string fromEmail, string subject, string bodyText, string? messageId,
        IReadOnlyList<string> inReplyToOrReferences, DateTime receivedAtUtc, CancellationToken ct = default)
    {
        var cleanId = string.IsNullOrWhiteSpace(messageId) ? null : messageId.Trim().Trim('<', '>');
        if (cleanId != null)
        {
            var existing = await _db.LeadActivities.AsNoTracking()
                .Where(a => a.MessageId == cleanId && a.Type == LeadActivityType.EmailInbound)
                .Select(a => (int?)a.LeadId).FirstOrDefaultAsync(ct);
            if (existing != null) return existing;
        }

        var leadId = await FindLeadIdAsync(fromEmail, subject, inReplyToOrReferences, ct);
        if (leadId == null) return null;

        var title = LeadEmailHtml.SingleLine(subject, 300);
        var body = StripControl(bodyText);
        if (body.Length > 4000) body = body[..4000];
        var at = receivedAtUtc == default || receivedAtUtc > DateTime.UtcNow ? DateTime.UtcNow : receivedAtUtc;

        await _activity.AddAsync(new LeadActivityRequest
        {
            LeadId = leadId.Value,
            Type = LeadActivityType.EmailInbound,
            Direction = LeadActivityDirection.Inbound,
            Title = title.Length == 0 ? null : title,
            Body = body.Length == 0 ? null : body,
            MessageId = cleanId,
            DataJson = JsonSerializer.Serialize(new { from = LeadNormalizer.NormalizeEmail(fromEmail) }),
            OccurredAtUtc = at,
            IsSystem = false
        }, true, ct);

        var hasOwner = await _db.Leads.AsNoTracking().AnyAsync(l => l.Id == leadId.Value && l.OwnerUserId != null, ct);
        await _notify.NotifyAsync(hasOwner ? LeadNotificationKind.InboundReply : LeadNotificationKind.UnassignedLead, leadId.Value, null, null, ct);
        return leadId;
    }

    public async Task<bool> IsInboundCandidateAsync(string fromEmail, string? subject, string? messageId,
        IReadOnlyList<string> inReplyToOrReferences, CancellationToken ct = default)
    {
        var cacheKey = "leadcomm:probe:" + (messageId ?? (fromEmail + "|" + subject));
        if (_cache.TryGetValue(cacheKey, out bool cached)) return cached;

        var cleanId = string.IsNullOrWhiteSpace(messageId) ? null : messageId.Trim().Trim('<', '>');
        var result = false;
        var already = cleanId != null && await _db.LeadActivities.AsNoTracking()
            .AnyAsync(a => a.MessageId == cleanId && a.Type == LeadActivityType.EmailInbound, ct);
        if (!already) result = await FindLeadIdAsync(fromEmail, subject, inReplyToOrReferences, ct) != null;

        // Negative answers are remembered so the 30-day mailbox window is not re-checked on every poll.
        if (!result) _cache.Set(cacheKey, false, TimeSpan.FromMinutes(30));
        return result;
    }

    /// <summary>Lead for an inbound email: lead thread tag / Message-ID, then a legacy contact thread, then the sender's OPEN lead.</summary>
    private async Task<int?> FindLeadIdAsync(string fromEmail, string? subject, IReadOnlyList<string> refs, CancellationToken ct)
    {
        var candidate = await ResolveRawAsync(fromEmail, subject, refs, ct);
        if (candidate == null) return null;

        // Follow a manual merge one hop to the primary lead; skip anonymized leads.
        var row = await _db.Leads.AsNoTracking().Where(l => l.Id == candidate.Value)
            .Select(l => new { l.Id, l.MergedIntoLeadId, l.AnonymizedAt }).FirstOrDefaultAsync(ct);
        if (row == null) return null;
        if (row.MergedIntoLeadId.HasValue)
        {
            row = await _db.Leads.AsNoTracking().Where(l => l.Id == row.MergedIntoLeadId.Value)
                .Select(l => new { l.Id, l.MergedIntoLeadId, l.AnonymizedAt }).FirstOrDefaultAsync(ct);
            if (row == null) return null;
        }
        return row.AnonymizedAt == null ? row.Id : null;
    }

    private async Task<int?> ResolveRawAsync(string fromEmail, string? subject, IReadOnlyList<string> refs, CancellationToken ct)
    {
        var email = LeadNormalizer.NormalizeEmail(fromEmail);
        if (email == null) return null;

        // A thread tag (subject / Message-ID) carries a guessable lead id, so it is only trusted when the SENDER is the lead's own
        // email address. Anything else is not attached (it would let anyone write into any lead's timeline).
        var tagged = LeadEmailThreading.FindLeadId(refs, subject);
        if (tagged.HasValue)
        {
            var senderOwnsLead = await _db.Leads.AsNoTracking().AnyAsync(l => l.Id == tagged.Value && l.NormalizedEmail == email, ct);
            if (senderOwnsLead) return tagged;
        }

        var contactId = ContactThreading.FindContactId(refs, subject);
        if (contactId.HasValue)
        {
            var viaContact = await _db.Leads.AsNoTracking().Where(l => l.LegacyContactId == contactId.Value)
                .Select(l => new { l.Id, l.NormalizedEmail }).FirstOrDefaultAsync(ct);
            if (viaContact != null)
            {
                var contactEmail = viaContact.NormalizedEmail == email
                    ? email
                    : LeadNormalizer.NormalizeEmail(await _db.Contacts.AsNoTracking().IgnoreQueryFilters()
                        .Where(c => c.Id == contactId.Value).Select(c => c.Email).FirstOrDefaultAsync(ct));
                if (contactEmail == email) return viaContact.Id;
            }
        }

        // Same definition as the duplicate matcher: the primary's email OR the email of a manually merged secondary.
        var viaMerged = _db.Leads.Where(s => s.MergedIntoLeadId != null && s.NormalizedEmail == email).Select(s => s.MergedIntoLeadId);
        return await _db.Leads.AsNoTracking()
            .Where(l => (l.NormalizedEmail == email || viaMerged.Contains(l.Id)) && !l.IsClosed && l.MergedIntoLeadId == null && l.AnonymizedAt == null)
            .OrderBy(l => l.Id).Select(l => (int?)l.Id).FirstOrDefaultAsync(ct);
    }

    private static string StripControl(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            if (!char.IsControl(c) || c is '\n' or '\t') sb.Append(c);
        return sb.ToString().Replace("\t", " ").Trim();
    }
}
