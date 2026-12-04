using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

/// <summary>
/// Reads the site mailbox over IMAP (read-only: nothing is moved, flagged or deleted) and stores
/// every email that answers one of our contact replies as an incoming <see cref="ContactReply"/>,
/// so the whole conversation is visible on the contact message page.
/// </summary>
public class ContactInboxService : IContactInboxService
{
    private const int MaxMessageLength = 20_000;

    // One sync at a time per process (background timer and the "Check now" button can overlap).
    private static readonly SemaphoreSlim SyncLock = new(1, 1);

    private static readonly Regex[] QuoteMarkers =
    {
        new(@"^On\s[^\n]{0,250}(\n[^\n]{0,250})?wrote:", RegexOptions.Multiline | RegexOptions.IgnoreCase),
        new(@"^-{2,}\s*Original Message\s*-{2,}", RegexOptions.Multiline | RegexOptions.IgnoreCase),
        new(@"^_{10,}\s*$", RegexOptions.Multiline),
        new(@"^From:\s[^\n]+\n(Sent|Date):\s", RegexOptions.Multiline | RegexOptions.IgnoreCase),
        new(@"^>", RegexOptions.Multiline)
    };

    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<ContactInboxService> _logger;

    private readonly ISecretProtector? _protector;
    private readonly ILeadCommunicationService? _leadComm;

    public ContactInboxService(IUnitOfWork unitOfWork, ILogger<ContactInboxService> logger, ISecretProtector? protector = null,
        ILeadCommunicationService? leadComm = null)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
        _protector = protector;
        _leadComm = leadComm;
    }

    public async Task<InboxSyncResult> SyncAsync(CancellationToken ct = default)
    {
        var settings = await LoadSettingsAsync();
        var result = new InboxSyncResult { Enabled = settings.Imap.Enabled };
        if (!settings.Imap.Enabled) return result;

        if (string.IsNullOrWhiteSpace(settings.Imap.Host) || string.IsNullOrWhiteSpace(settings.Username))
        {
            result.Error = "IMAP is enabled but the host or username is missing (Admin → Settings → Email).";
            return result;
        }

        if (!await SyncLock.WaitAsync(TimeSpan.Zero, ct))
        {
            result.Success = true; // another sync is already running
            return result;
        }

        try
        {
            using var client = new ImapClient { Timeout = 30_000 };
            // 993 = implicit TLS (the usual IMAP port); otherwise upgrade with STARTTLS when asked to.
            var socket = settings.Imap.Port == 993
                ? SecureSocketOptions.SslOnConnect
                : settings.Imap.UseSsl ? SecureSocketOptions.StartTlsWhenAvailable : SecureSocketOptions.None;

            await client.ConnectAsync(settings.Imap.Host, settings.Imap.Port, socket, ct);
            await client.AuthenticateAsync(settings.Username, settings.Password ?? string.Empty, ct);

            var folder = string.Equals(settings.Imap.Folder, "INBOX", StringComparison.OrdinalIgnoreCase)
                ? client.Inbox
                : await client.GetFolderAsync(settings.Imap.Folder, ct);
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);

            result.Imported = await ImportAsync(folder, settings, ct);
            await client.DisconnectAsync(true, ct);
            result.Success = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Contact inbox sync failed");
            result.Error = ex is AuthenticationException
                ? "The mail server rejected the IMAP username/password."
                : $"Could not read the mailbox: {ex.Message}";
        }
        finally
        {
            SyncLock.Release();
        }

        return result;
    }

    private async Task<int> ImportAsync(IMailFolder folder, LoadedSettings settings, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-Math.Clamp(settings.Imap.LookbackDays, 1, 365));
        var uids = await folder.SearchAsync(SearchQuery.DeliveredAfter(since), ct);
        if (uids.Count == 0) return 0;

        var summaries = await folder.FetchAsync(uids,
            new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.References), ct);

        // Emails that answer one of our replies, identified by Message-ID reference or subject tag.
        var candidates = new List<(UniqueId Uid, int ContactId, string MessageId)>();
        // Emails that may belong to a lead (lead thread tag, legacy contact thread or an open lead's address).
        var leadCandidates = new List<(UniqueId Uid, string MessageId)>();
        foreach (var summary in summaries)
        {
            var envelope = summary.Envelope;
            if (envelope == null) continue;

            var from = envelope.From.Mailboxes.FirstOrDefault();
            if (from != null && settings.FromEmail != null
                && string.Equals(from.Address, settings.FromEmail, StringComparison.OrdinalIgnoreCase))
            {
                continue; // a copy of our own email
            }

            var referenced = new List<string?> { envelope.InReplyTo };
            if (summary.References != null) referenced.AddRange(summary.References);

            var contactId = ContactThreading.FindContactId(referenced, envelope.Subject);
            var messageId = NormalizeMessageId(envelope.MessageId) ?? $"imap-{folder.UidValidity}-{summary.UniqueId.Id}@{settings.Imap.Host}";

            if (_leadComm is ILeadInboundProbe probe && from != null
                && await probe.IsInboundCandidateAsync(from.Address, envelope.Subject, messageId,
                    referenced.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).ToList(), ct))
            {
                leadCandidates.Add((summary.UniqueId, messageId));
            }

            if (contactId == null) continue;
            candidates.Add((summary.UniqueId, contactId.Value, messageId));
        }

        if (candidates.Count == 0 && leadCandidates.Count == 0) return 0;

        var messageIds = candidates.Select(c => c.MessageId).ToList();
        var alreadyImported = (await _unitOfWork.ContactReplies.QueryIgnoreFilters()
                .Where(r => r.EmailMessageId != null && messageIds.Contains(r.EmailMessageId))
                .Select(r => r.EmailMessageId!)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var contactIds = candidates.Select(c => c.ContactId).Distinct().ToList();
        var contacts = await _unitOfWork.Contacts.Query()
            .Where(c => contactIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var imported = 0;
        foreach (var candidate in candidates)
        {
            if (alreadyImported.Contains(candidate.MessageId) || !contacts.TryGetValue(candidate.ContactId, out var contact)) continue;

            try
            {
                var message = await folder.GetMessageAsync(candidate.Uid, ct);
                var sender = message.From.Mailboxes.FirstOrDefault();
                var subject = message.Subject ?? string.Empty;

                await _unitOfWork.ContactReplies.AddAsync(new ContactReply
                {
                    ContactId = contact.Id,
                    IsIncoming = true,
                    Subject = subject.Length > 300 ? subject[..300] : subject,
                    Message = ExtractReplyText(message),
                    FromName = Limit(sender?.Name is { Length: > 0 } name ? name : sender?.Address ?? contact.Name, 256),
                    FromEmail = Limit(sender?.Address ?? string.Empty, 256),
                    ToEmail = Limit(settings.FromEmail ?? string.Empty, 256),
                    EmailMessageId = candidate.MessageId,
                    MessageDate = message.Date == DateTimeOffset.MinValue ? DateTime.UtcNow : message.Date.UtcDateTime
                });

                // Surface the conversation again in the admin list.
                contact.IsRead = false;
                await _unitOfWork.Contacts.UpdateAsync(contact);
                await _unitOfWork.SaveChangesAsync();

                alreadyImported.Add(candidate.MessageId);
                imported++;
            }
            catch (DbUpdateException ex)
            {
                // Most likely imported concurrently (unique EmailMessageId); skip it.
                _logger.LogInformation(ex, "Skipped email {MessageId} for contact {ContactId}", candidate.MessageId, candidate.ContactId);
                _unitOfWork.ClearTracking();
            }
        }

        if (_leadComm != null)
        {
            foreach (var lc in leadCandidates)
            {
                try
                {
                    var message = await folder.GetMessageAsync(lc.Uid, ct);
                    var sender = message.From.Mailboxes.FirstOrDefault();
                    if (sender == null) continue;
                    var refs = new List<string>();
                    if (!string.IsNullOrWhiteSpace(message.InReplyTo)) refs.Add(message.InReplyTo);
                    refs.AddRange(message.References.Where(r => !string.IsNullOrWhiteSpace(r)));
                    await _leadComm.AttachInboundEmailAsync(sender.Address, message.Subject ?? string.Empty, ExtractReplyText(message),
                        lc.MessageId, refs, message.Date == DateTimeOffset.MinValue ? DateTime.UtcNow : message.Date.UtcDateTime, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogInformation(ex, "Could not attach email {MessageId} to a lead", lc.MessageId);
                }
            }
        }

        if (imported > 0)
        {
            _logger.LogInformation("Imported {Count} email replies into contact conversations", imported);
        }
        return imported;
    }

    /// <summary>The new text of the email, without the quoted conversation underneath it.</summary>
    public static string ExtractReplyText(MimeMessage message)
    {
        var text = message.TextBody;
        if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(message.HtmlBody))
        {
            text = HtmlToText(message.HtmlBody);
        }

        text = (text ?? string.Empty).Replace("\r\n", "\n").Trim();

        var cut = QuoteMarkers
            .Select(r => r.Match(text))
            .Where(m => m.Success && m.Index > 0)
            .Select(m => m.Index)
            .DefaultIfEmpty(-1)
            .Min();

        var reply = cut > 0 ? text[..cut].TrimEnd() : text;
        if (string.IsNullOrWhiteSpace(reply)) reply = text;
        if (string.IsNullOrWhiteSpace(reply)) reply = "(empty message)";

        return reply.Length > MaxMessageLength ? reply[..MaxMessageLength] + "…" : reply;
    }

    private static string HtmlToText(string html)
    {
        var text = Regex.Replace(html, @"<(script|style)[^>]*>[\s\S]*?</\1>", string.Empty, RegexOptions.IgnoreCase);
        // Gmail/Outlook wrap the quoted conversation in these; drop it before flattening.
        text = Regex.Replace(text, @"<(blockquote)[^>]*>[\s\S]*</\1>", string.Empty, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<div class=""?gmail_quote[\s\S]*", string.Empty, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<br\s*/?>|</p>|</div>|</li>|</tr>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", string.Empty);
        text = System.Net.WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[ \t]+\n", "\n");
        return Regex.Replace(text, @"\n{3,}", "\n\n");
    }

    private static string? NormalizeMessageId(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Limit(id.Trim().Trim('<', '>'), 500);

    private static string Limit(string value, int max) => value.Length <= max ? value : value[..max];

    private async Task<LoadedSettings> LoadSettingsAsync()
    {
        // Transparent one-time migration of legacy plain-text mail passwords (runs on the first poll after upgrade).
        if (_protector != null)
        {
            await MailSecretCodec.MigrateAsync(_unitOfWork, _protector, "smtp_password");
            await MailSecretCodec.MigrateAsync(_unitOfWork, _protector, "imap_password");
        }

        var rows = await _unitOfWork.Settings.Query()
            .Where(s => s.Key.StartsWith("imap_") || s.Key.StartsWith("smtp_"))
            .ToDictionaryAsync(s => s.Key, s => s.Value);

        string? Get(string key) => rows.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

        var imap = ReadImapSettings(Get);
        // Decrypt for the IMAP login only; an undecryptable value falls back to the SMTP password.
        var imapPassword = MailSecretCodec.Reveal(_protector, imap.Password);
        var smtpPassword = MailSecretCodec.Reveal(_protector, Get("smtp_password"));
        imap.Password = null;
        return new LoadedSettings
        {
            Imap = imap,
            Username = imap.Username ?? Get("smtp_username"),
            Password = imapPassword ?? smtpPassword,
            FromEmail = Get("smtp_from_email")
        };
    }

    internal static ImapSettingsDto ReadImapSettings(Func<string, string?> get) => new()
    {
        Enabled = string.Equals(get("imap_enabled"), "true", StringComparison.OrdinalIgnoreCase),
        Host = get("imap_host") ?? get("smtp_host"),
        Port = int.TryParse(get("imap_port"), out var port) ? port : 993,
        UseSsl = !string.Equals(get("imap_use_ssl"), "false", StringComparison.OrdinalIgnoreCase),
        Username = get("imap_username"),
        Password = get("imap_password"),
        Folder = get("imap_folder") ?? "INBOX",
        LookbackDays = int.TryParse(get("imap_lookback_days"), out var days) ? days : 30
    };

    private sealed class LoadedSettings
    {
        public ImapSettingsDto Imap { get; init; } = new();
        public string? Username { get; init; }
        public string? Password { get; init; }
        public string? FromEmail { get; init; }
    }
}
