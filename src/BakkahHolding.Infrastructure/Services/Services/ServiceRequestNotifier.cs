using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.ServiceMarketplace;

/// <summary>
/// M6: in-app notification (UserNotification) plus a best-effort email for service request events.
/// Email failures never fail the business operation.
/// </summary>
public sealed class ServiceRequestNotifier
{
    private readonly ApplicationDbContext _db;
    private readonly IEmailService _email;
    private readonly ILocalizer _l;
    private readonly ISiteSettings _site;
    private readonly IMoneyFormatter _money;
    private readonly ILogger<ServiceRequestNotifier> _log;

    public ServiceRequestNotifier(
        ApplicationDbContext db, IEmailService email, ILocalizer localizer, ISiteSettings site,
        IMoneyFormatter money, ILogger<ServiceRequestNotifier> log)
    {
        _db = db;
        _email = email;
        _l = localizer;
        _site = site;
        _money = money;
        _log = log;
    }

    public static string CustomerUrl(int id) => $"/User/ServiceRequests/Details/{id}";
    public static string ProviderUrl(int id) => $"/User/ProviderRequests/Details/{id}";

    /// <summary>Tells the customer the request moved to its current status.</summary>
    public async Task NotifyCustomerStatusAsync(ServiceRequest r, CancellationToken ct = default)
    {
        var type = r.Status switch
        {
            ServiceRequestStatus.Completed => NotificationType.Success,
            ServiceRequestStatus.Cancelled or ServiceRequestStatus.Rejected => NotificationType.Warning,
            _ => NotificationType.Info
        };
        await NotifyUserAsync(r.UserId, r.ContactEmail, new Msg("services.notify.title", _ => new object?[] { r.ReferenceNo }),
            new Msg("services.notify.status." + r.Status, lang => new object?[]
            {
                r.ReferenceNo,
                r.QuotedAmount.HasValue ? _money.Format(r.QuotedAmount.Value, lang, r.Currency) : ""
            }),
            CustomerUrl(r.Id), type, ct);
    }

    /// <summary>Tells the customer about a payment or receipt message.</summary>
    public Task NotifyCustomerAsync(ServiceRequest r, string messageKey, NotificationType type, CancellationToken ct = default)
        => NotifyUserAsync(r.UserId, r.ContactEmail, new Msg("services.notify.title", _ => new object?[] { r.ReferenceNo }),
            new Msg(messageKey, _ => new object?[] { r.ReferenceNo }), CustomerUrl(r.Id), type, ct);

    /// <summary>Tells a provider about an assignment or a cancellation of their job.</summary>
    public Task NotifyProviderAsync(ServiceRequest r, string providerUserId, string messageKey, CancellationToken ct = default)
        => NotifyUserAsync(providerUserId, null, new Msg("services.notify.title", _ => new object?[] { r.ReferenceNo }),
            new Msg(messageKey, _ => new object?[] { r.ReferenceNo }), ProviderUrl(r.Id), NotificationType.Info, ct);

    /// <summary>Emails the office that a new request arrived (best effort).</summary>
    public async Task NotifyOfficeNewRequestAsync(ServiceRequest r, string serviceName, CancellationToken ct = default)
    {
        try
        {
            var to = _site.Current.Contact.Email;
            if (string.IsNullOrWhiteSpace(to)) return;
            var siteName = _site.Current.Branding.SiteName.Get(_l.Language);
            var subject = _l.Get("services.mail.newRequestSubject", siteName, r.ReferenceNo);
            var body = BuildHtml(_l.Get("services.mail.newRequestBody", r.ReferenceNo, serviceName, r.ContactName, r.ContactPhone), siteName);
            await _email.SendEmailAsync(to, subject, body);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not email the office about service request {Reference}", r.ReferenceNo);
        }
    }

    /// <summary>A localizable text: a translation key plus per-language arguments.</summary>
    private sealed record Msg(string Key, Func<string, object?[]> Args)
    {
        public string In(ILocalizer l, string lang) => l.GetIn(lang, Key, Args(lang));
        /// <summary>"key|arg1|arg2" - resolved at display time in the viewer's language (see BakkahRazorPage.Flash).</summary>
        public string Stored() => Key + string.Concat(Args("en").Select(a => "|" + (a?.ToString() ?? "").Replace("|", "/")));
    }

    private async Task NotifyUserAsync(
        string userId, string? emailOverride, Msg title, Msg message, string actionUrl,
        NotificationType type, CancellationToken ct)
    {
        try
        {
            _db.UserNotifications.Add(new UserNotification
            {
                UserId = userId,
                Title = Truncate(title.Stored(), 200),
                Message = Truncate(message.Stored(), 1000),
                Type = type,
                ActionUrl = actionUrl
            });
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not store a service notification for user {UserId}", userId);
        }

        try
        {
            var to = emailOverride;
            if (string.IsNullOrWhiteSpace(to))
                to = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(to)) return;
            var siteName = _site.Current.Branding.SiteName.Get(_l.Language);
            // The recipient's language is not stored, and the person who triggered this may not share it: write both.
            var first = _l.Language == "bn" ? "bn" : "en";
            var second = first == "bn" ? "en" : "bn";
            var subject = title.In(_l, first) + " / " + title.In(_l, second) + " - " + siteName;
            var html = "<p>" + WebUtility.HtmlEncode(message.In(_l, first)) + "</p><p>" + WebUtility.HtmlEncode(message.In(_l, second)) + "</p><p>" + WebUtility.HtmlEncode(siteName) + "</p>";
            await _email.SendEmailAsync(to, subject, html);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not email a service notification to user {UserId}", userId);
        }
    }

    private static string BuildHtml(string message, string siteName)
        => "<p>" + WebUtility.HtmlEncode(message) + "</p><p>" + WebUtility.HtmlEncode(siteName) + "</p>";

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
