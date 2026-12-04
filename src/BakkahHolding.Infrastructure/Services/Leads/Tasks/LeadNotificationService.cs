using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Common;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// LM3: in-app (UserNotification, stored as translation key + args and resolved in the viewer language) and email
/// notifications for the lead system. The text never contains the lead name, phone or email, only the reference
/// number and a deep link. Never throws: a failure is logged (exception type only) and swallowed.
/// </summary>
public sealed class LeadNotificationService : ILeadNotificationService
{
    private const int MaxRecipients = 50;
    private const int MaxDetailLength = 200;

    private readonly ApplicationDbContext _db;
    private readonly ILeadSettingsService _settings;
    private readonly IEmailService _email;
    private readonly ILocalizer _loc;
    private readonly ISiteSettings _site;
    private readonly ILogger<LeadNotificationService> _log;

    public LeadNotificationService(
        ApplicationDbContext db, ILeadSettingsService settings, IEmailService email, ILocalizer loc,
        ISiteSettings site, ILogger<LeadNotificationService> log)
    {
        _db = db;
        _settings = settings;
        _email = email;
        _loc = loc;
        _site = site;
        _log = log;
    }

    public async Task NotifyAsync(LeadNotificationKind kind, int leadId, IReadOnlyCollection<string>? recipientUserIds = null,
        string? detail = null, CancellationToken ct = default) =>
        await TryNotifyAsync(kind, leadId, recipientUserIds, detail, ct);

    public async Task<bool> TryNotifyAsync(LeadNotificationKind kind, int leadId, IReadOnlyCollection<string>? recipientUserIds = null,
        string? detail = null, CancellationToken ct = default)
    {
        try
        {
            var lead = await _db.Leads.AsNoTracking().Where(l => l.Id == leadId)
                .Select(l => new LeadInfo(l.Id, l.ReferenceNo, l.OwnerUserId, l.TeamId))
                .FirstOrDefaultAsync(ct);
            if (lead == null) return true;

            var settings = await _settings.GetAsync(ct);
            var ids = await ResolveRecipientsAsync(kind, lead, recipientUserIds, settings, ct);

            var recipients = ids.Count == 0 ? new List<Recipient>() : await ActiveRecipientsAsync(ids, ct);
            if (recipients.Count == 0 && kind != LeadNotificationKind.UnassignedLead)
            {
                // The owner / assignee is inactive or gone: managers take the alert so it is not silently lost.
                var managers = await GetManagerIdsAsync(ct);
                if (managers.Count > 0) recipients = await ActiveRecipientsAsync(managers, ct);
            }
            if (recipients.Count == 0) return true;

            var (titleKey, bodyKey) = Keys(kind);
            var arg = IsTaskKind(kind) ? Cut(Clean(detail), MaxDetailLength) : lead.ReferenceNo;
            var url = "/Admin/Leads/Details/" + lead.Id;
            var type = Tone(kind);

            foreach (var r in recipients)
            {
                _db.UserNotifications.Add(new UserNotification
                {
                    UserId = r.UserId,
                    Title = NotificationText.Make(titleKey),
                    Message = NotificationText.Make(bodyKey, arg),
                    Type = type,
                    ActionUrl = url
                });
            }
            await _db.SaveChangesAsync(ct);

            // The in-app rows are committed: the alert is delivered. A failing email setup must not make the caller release the claim and re-send.
            if (settings.EmailNotificationsEnabled)
            {
                try { await SendEmailsAsync(recipients, titleKey, bodyKey, arg, lead, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning("Lead notification email setup failed: {Type}", ex.GetType().Name);
                }
            }
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Type only: the message could contain data from the database.
            _log.LogWarning("Lead notification {Kind} for lead {LeadId} failed: {Type}", kind, leadId, ex.GetType().Name);
            foreach (var e in _db.ChangeTracker.Entries<UserNotification>().Where(e => e.State == EntityState.Added).ToList())
                e.State = EntityState.Detached;
            return false;
        }
    }

    private async Task<List<Recipient>> ActiveRecipientsAsync(IReadOnlyCollection<string> ids, CancellationToken ct) =>
        await _db.Users.AsNoTracking()
            .Where(u => u.IsActive && ids.Contains(u.Id))
            .Select(u => new Recipient(u.Id, u.Email))
            .Take(MaxRecipients)
            .ToListAsync(ct);

    // ---------------------------------------------------------------- recipients

    private async Task<IReadOnlyCollection<string>> ResolveRecipientsAsync(
        LeadNotificationKind kind, LeadInfo lead, IReadOnlyCollection<string>? explicitIds, LeadSettingsModel settings, CancellationToken ct)
    {
        if (explicitIds is { Count: > 0 })
            return explicitIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().Take(MaxRecipients).ToList();

        switch (kind)
        {
            case LeadNotificationKind.UnassignedLead:
                if (!settings.NotifyManagersOnUnassigned) return Array.Empty<string>();
                return await GetManagerIdsAsync(ct);

            case LeadNotificationKind.SlaEscalation:
            {
                if (lead.TeamId != null)
                {
                    var manager = await _db.LeadTeams.AsNoTracking()
                        .Where(t => t.Id == lead.TeamId && t.IsActive)
                        .Select(t => t.ManagerUserId).FirstOrDefaultAsync(ct);
                    if (!string.IsNullOrWhiteSpace(manager)) return new[] { manager };
                }
                return string.IsNullOrWhiteSpace(settings.EscalationUserId)
                    ? Array.Empty<string>()
                    : new[] { settings.EscalationUserId };
            }

            default:
                if (!string.IsNullOrWhiteSpace(lead.OwnerUserId)) return new[] { lead.OwnerUserId };
                return await GetManagerIdsAsync(ct);
        }
    }

    /// <summary>Active users holding leads.view.all (through role claims) plus SuperAdmins.</summary>
    private async Task<IReadOnlyCollection<string>> GetManagerIdsAsync(CancellationToken ct)
    {
        var roleIds = _db.RoleClaims
            .Where(c => c.ClaimType == RoleNames.PermissionClaimType && c.ClaimValue == Permissions.Leads.ViewAll)
            .Select(c => c.RoleId)
            .Union(_db.Roles.Where(r => r.Name == RoleNames.SuperAdmin).Select(r => r.Id));

        var userIds = _db.UserRoles.Where(ur => roleIds.Contains(ur.RoleId)).Select(ur => ur.UserId);

        return await _db.Users.AsNoTracking()
            .Where(u => u.IsActive && userIds.Contains(u.Id))
            .Select(u => u.Id)
            .Take(MaxRecipients)
            .ToListAsync(ct);
    }

    // ---------------------------------------------------------------- email

    private async Task SendEmailsAsync(IReadOnlyList<Recipient> recipients, string titleKey, string bodyKey, string arg,
        LeadInfo lead, CancellationToken ct)
    {
        if (!await _email.IsSmtpConfiguredAsync()) return;

        var site = await _site.GetAsync(ct);
        var baseUrl = (site.Branding.WebsiteUrl ?? string.Empty).TrimEnd('/');
        var link = baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? baseUrl + "/Admin/Leads/Details/" + lead.Id
            : null;

        var subject = _loc.GetIn("en", titleKey) + " / " + _loc.GetIn("bn", titleKey) + " (" + lead.ReferenceNo + ")";
        var html = new StringBuilder();
        foreach (var lang in new[] { "en", "bn" })
        {
            html.Append("<p><strong>").Append(WebUtility.HtmlEncode(_loc.GetIn(lang, titleKey))).Append("</strong><br/>")
                .Append(WebUtility.HtmlEncode(_loc.GetIn(lang, bodyKey, arg))).Append("</p>");
        }
        if (link != null)
            html.Append("<p><a href=\"").Append(WebUtility.HtmlEncode(link)).Append("\">")
                .Append(WebUtility.HtmlEncode(lead.ReferenceNo)).Append("</a></p>");
        var body = html.ToString();

        foreach (var r in recipients)
        {
            if (string.IsNullOrWhiteSpace(r.Email)) continue;
            try { await _email.SendEmailAsync(r.Email, subject, body, true); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning("Lead notification email failed: {Type}", ex.GetType().Name);
            }
        }
    }

    // ---------------------------------------------------------------- helpers

    private static bool IsTaskKind(LeadNotificationKind kind) =>
        kind is LeadNotificationKind.TaskReminder or LeadNotificationKind.TaskOverdue;

    private static NotificationType Tone(LeadNotificationKind kind) => kind switch
    {
        LeadNotificationKind.SlaBreach or LeadNotificationKind.SlaEscalation or LeadNotificationKind.TaskOverdue
            or LeadNotificationKind.StaleLead => NotificationType.Warning,
        LeadNotificationKind.LeadWon => NotificationType.Success,
        _ => NotificationType.Info
    };

    private static (string Title, string Body) Keys(LeadNotificationKind kind)
    {
        var name = kind switch
        {
            LeadNotificationKind.NewLeadAssigned => "newLeadAssigned",
            LeadNotificationKind.DuplicateMerged => "duplicateMerged",
            LeadNotificationKind.TaskReminder => "taskReminder",
            LeadNotificationKind.TaskOverdue => "taskOverdue",
            LeadNotificationKind.SlaBreach => "slaBreach",
            LeadNotificationKind.SlaEscalation => "slaEscalation",
            LeadNotificationKind.StaleLead => "staleLead",
            LeadNotificationKind.LeadReassigned => "leadReassigned",
            LeadNotificationKind.LeadWon => "leadWon",
            LeadNotificationKind.InboundReply => "inboundReply",
            LeadNotificationKind.UnassignedLead => "unassignedLead",
            _ => "newLeadAssigned"
        };
        return ("leads.notify." + name + ".title", "leads.notify." + name + ".body");
    }

    /// <summary>Strips control characters (the detail ends up in a notification row and an email).</summary>
    private static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(char.IsControl(c) ? ' ' : c);
        return sb.ToString().Trim();
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed record LeadInfo(int Id, string ReferenceNo, string? OwnerUserId, int? TeamId);

    private sealed record Recipient(string UserId, string? Email);
}
