using System.Globalization;
using System.Net;
using System.Text;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BakkahHolding.Infrastructure.Services.BookingInstallments;

/// <summary>
/// Emails customers about installments that are due soon (settings: reminder days) or overdue (weekly).
/// Messages carry English and Bangla. LastReminderAt on the installment prevents repeats within the same (business) day, across restarts and instances.
/// </summary>
public sealed class InstallmentReminderService
{
    private readonly ApplicationDbContext _db;
    private readonly ISiteSettings _settings;
    private readonly IEmailService _email;
    private readonly IMoneyFormatter _money;
    private readonly ILocalizer _loc;
    private readonly ILogger<InstallmentReminderService> _log;

    public InstallmentReminderService(
        ApplicationDbContext db, ISiteSettings settings, IEmailService email, IMoneyFormatter money,
        ILocalizer loc, ILogger<InstallmentReminderService> log)
    {
        _db = db;
        _settings = settings;
        _email = email;
        _money = money;
        _loc = loc;
        _log = log;
    }

    /// <summary>Sends today's reminders. Returns the number of emails sent.</summary>
    public async Task<int> SendDueRemindersAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var pay = (await _settings.GetAsync(ct)).Payment;
        var today = BusinessTime.LocalDate(nowUtc);
        var dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(today, DateTimeKind.Unspecified), BusinessTime.Zone);

        var reminderDays = pay.ReminderDays.Where(d => d >= 0 && d <= 60).Distinct().ToList();
        var sent = 0;

        foreach (var offset in reminderDays)
        {
            var target = today.AddDays(offset);
            var next = target.AddDays(1);
            var lines = await BaseQuery()
                .Where(i => (i.Status == InstallmentStatus.Pending || i.Status == InstallmentStatus.PartiallyPaid)
                    && i.DueDate >= target && i.DueDate < next
                    && (i.LastReminderAt == null || i.LastReminderAt < dayStartUtc))
                .Take(500).ToListAsync(ct);
            foreach (var line in lines)
                if (await TrySendAsync(line, today, "due" + offset, overdue: false, ct)) sent++;
        }

        // Overdue: remind every 7 days after the due date.
        var overdue = await BaseQuery().Where(i => i.Status == InstallmentStatus.Overdue
            && (i.LastReminderAt == null || i.LastReminderAt < dayStartUtc)).Take(500).ToListAsync(ct);
        foreach (var line in overdue)
        {
            var days = (today - line.DueDate.Date).Days;
            if (days > 0 && days % 7 == 0 && await TrySendAsync(line, today, "overdue", overdue: true, ct)) sent++;
        }

        return sent;
    }

    /// <summary>Admin "Send reminder" button. False when there is nobody to email or nothing outstanding.</summary>
    public async Task<bool> SendReminderAsync(int installmentId, CancellationToken ct = default)
    {
        var line = await BaseQuery().FirstOrDefaultAsync(i => i.Id == installmentId, ct);
        if (line == null) return false;
        return await TrySendAsync(line, BusinessTime.Today, "manual", line.Status == InstallmentStatus.Overdue, ct);
    }

    private IQueryable<Installment> BaseQuery() =>
        _db.Installments.AsNoTracking()
            .Include(i => i.Plan).ThenInclude(p => p!.Booking).ThenInclude(b => b!.Property).IgnoreQueryFilters()
            .Where(i => i.Number > 0 && i.Plan!.Status == InstallmentPlanStatus.Active
                && i.Plan.Booking!.Status != BookingStatus.Cancelled && i.Plan.Booking.Status != BookingStatus.Expired);

    private async Task<bool> TrySendAsync(Installment line, DateTime today, string kind, bool overdue, CancellationToken ct)
    {
        if (line.OutstandingAmount <= 0) return false;
        var booking = line.Plan?.Booking;
        if (booking == null) return false;

        var to = booking.ContactEmail;
        if (string.IsNullOrWhiteSpace(to))
            to = await _db.Users.AsNoTracking().Where(u => u.Id == booking.UserId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(to) || !BookingRules.IsValidEmail(to))
            return false;

        var settings = await _settings.GetAsync(ct);
        var baseUrl = (settings.Branding.WebsiteUrl ?? string.Empty).TrimEnd('/');
        var link = baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? $"{baseUrl}/User/Installments/Details/{line.InstallmentPlanId}"
            : null;

        var previousUi = CultureInfo.CurrentUICulture;
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var body = new StringBuilder();
            string subject = string.Empty;
            foreach (var lang in new[] { "en", "bn" })
            {
                var culture = new CultureInfo(lang);
                CultureInfo.CurrentUICulture = culture;
                CultureInfo.CurrentCulture = culture;

                var siteName = settings.Branding.SiteName.Get(lang);
                var title = booking.Property == null ? booking.ReferenceNo : (lang == "bn" && !string.IsNullOrWhiteSpace(booking.Property.TitleBn) ? booking.Property.TitleBn! : booking.Property.Title);
                var amount = _money.Format(line.OutstandingAmount, lang, booking.Currency);
                var lineKey = line.Number == 0 ? _loc["booking.downPayment"] : _loc.Get("booking.installmentNo", line.Number);

                if (lang == "en") subject = _loc.Get(overdue ? "booking.email.subjectOverdue" : "booking.email.subjectDue", siteName, booking.ReferenceNo);

                body.Append("<div style=\"font-family:Arial,sans-serif;line-height:1.5\">");
                body.Append("<p>").Append(WebUtility.HtmlEncode(_loc.Get(overdue ? "booking.email.bodyOverdue" : "booking.email.bodyDue",
                    booking.ContactName ?? string.Empty, lineKey, title, amount, line.DueDate.ToString("d", culture)))).Append("</p>");
                if (link != null)
                    body.Append("<p><a href=\"").Append(WebUtility.HtmlEncode(link)).Append("\">")
                        .Append(WebUtility.HtmlEncode(_loc["booking.email.viewSchedule"])).Append("</a></p>");
                body.Append("<p>").Append(WebUtility.HtmlEncode(siteName)).Append("</p></div>");
                if (lang == "en") body.Append("<hr/>");
            }

            var ok = await _email.SendEmailAsync(to!, subject, body.ToString(), true);
            if (ok) await MarkSentAsync(line.Id, ct);
            return ok;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Installment reminder failed for installment {InstallmentId}.", line.Id);
            return false;
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
            CultureInfo.CurrentCulture = previous;
        }
    }

    private async Task MarkSentAsync(int installmentId, CancellationToken ct)
    {
        var tracked = await _db.Installments.FirstOrDefaultAsync(i => i.Id == installmentId, ct);
        if (tracked == null) return;
        tracked.LastReminderAt = DateTime.UtcNow;
        tracked.ReminderCount++;
        await _db.SaveChangesAsync(ct);
    }
}
