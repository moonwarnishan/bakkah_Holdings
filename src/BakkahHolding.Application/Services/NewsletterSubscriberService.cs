using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class NewsletterSubscriberService : INewsletterSubscriberService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailService _emailService;
    private readonly ISiteSettings? _siteSettings;
    private readonly IUnsubscribeTokenService? _tokens;

    public NewsletterSubscriberService(IUnitOfWork unitOfWork, IEmailService emailService, ISiteSettings? siteSettings = null,
        IUnsubscribeTokenService? tokens = null)
    {
        _tokens = tokens;
        _unitOfWork = unitOfWork;
        _emailService = emailService;
        _siteSettings = siteSettings;
    }

    public async Task<SubscribersPageResult> GetSubscribersAsync(string? search, string? status, int page, int pageSize)
    {
        var query = _unitOfWork.NewsletterSubscribers.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(s => s.Email.Contains(search));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (status == "active")
                query = query.Where(s => s.IsActive);
            else if (status == "unsubscribed")
                query = query.Where(s => !s.IsActive);
        }

        var totalItems = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var subscribers = await query
            .OrderByDescending(s => s.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var totalActive = await _unitOfWork.NewsletterSubscribers.CountAsync(s => s.IsActive);
        var totalUnsubscribed = await _unitOfWork.NewsletterSubscribers.CountAsync(s => !s.IsActive);

        return new SubscribersPageResult
        {
            Subscribers = subscribers,
            TotalItems = totalItems,
            TotalPages = totalPages,
            TotalActive = totalActive,
            TotalUnsubscribed = totalUnsubscribed
        };
    }

    public async Task<NewsletterSubscriber?> DeleteSubscriberAsync(int id, string deletedBy)
    {
        var subscriber = await _unitOfWork.NewsletterSubscribers.GetByIdAsync(id);
        if (subscriber != null)
        {
            subscriber.IsDeleted = true;
            subscriber.DeletedAt = DateTime.UtcNow;
            subscriber.DeletedBy = deletedBy;
            await _unitOfWork.NewsletterSubscribers.UpdateAsync(subscriber);
            await _unitOfWork.SaveChangesAsync();
        }
        return subscriber;
    }

    public async Task<NewsletterSubscriber?> ToggleStatusAsync(int id)
    {
        var subscriber = await _unitOfWork.NewsletterSubscribers.GetByIdAsync(id);
        if (subscriber != null)
        {
            subscriber.IsActive = !subscriber.IsActive;
            subscriber.UnsubscribedAt = subscriber.IsActive ? null : DateTime.UtcNow;
            await _unitOfWork.NewsletterSubscribers.UpdateAsync(subscriber);
            await _unitOfWork.SaveChangesAsync();
        }
        return subscriber;
    }

    public async Task<int> DeleteSelectedAsync(List<int> ids, string deletedBy)
    {
        if (ids == null || ids.Count == 0)
            return 0;

        var subscribers = await _unitOfWork.NewsletterSubscribers.Query()
            .Where(s => ids.Contains(s.Id))
            .ToListAsync();

        foreach (var s in subscribers)
        {
            s.IsDeleted = true;
            s.DeletedAt = DateTime.UtcNow;
            s.DeletedBy = deletedBy;
            await _unitOfWork.NewsletterSubscribers.UpdateAsync(s);
        }
        await _unitOfWork.SaveChangesAsync();

        return subscribers.Count;
    }

    public async Task<List<string>> GetActiveSubscriberEmailsAsync()
    {
        return await _unitOfWork.NewsletterSubscribers.Query()
            .Where(s => s.IsActive)
            .OrderBy(s => s.Email)
            .Select(s => s.Email)
            .ToListAsync();
    }

    public async Task<int> GetActiveSubscriberCountAsync()
    {
        return await _unitOfWork.NewsletterSubscribers.CountAsync(s => s.IsActive);
    }

    public async Task<BulkEmailResult> SendBulkEmailAsync(string subject, string content)
    {
        var subscribers = await GetActiveSubscriberEmailsAsync();
        var result = new BulkEmailResult();

        if (subscribers.Count == 0)
            return result;

        foreach (var email in subscribers)
        {
            try
            {
                var emailBody = BuildNewsletterHtml(subject, content, email);
                var sent = await _emailService.SendEmailAsync(email, subject, emailBody, true);
                if (sent)
                    result.SuccessCount++;
                else
                    result.FailCount++;
            }
            catch
            {
                result.FailCount++;
            }

            // Small delay to prevent rate limiting
            await Task.Delay(100);
        }

        return result;
    }

    public async Task<bool> SendTestEmailAsync(string testEmail, string subject, string content)
    {
        var emailBody = BuildNewsletterHtml(subject, content);
        return await _emailService.SendEmailAsync(testEmail, $"[TEST] {subject}", emailBody, true);
    }

    private string BuildNewsletterHtml(string subject, string content, string? recipient = null)
    {
        var b = EmailBrandView.From(_siteSettings);
        var site = _siteSettings?.Current;

        // Campaign text is written by an admin; line breaks become <br>.
        var htmlContent = content.Replace("\n", "<br>");

        var contact = new List<string> { EmailLayout.Encode(b.Name) };
        if (site != null)
        {
            var address = site.Contact.Address.Get(b.Lang);
            if (!string.IsNullOrWhiteSpace(address)) contact.Add(EmailLayout.Encode(address));
        }
        var unsubscribe = _tokens != null && !string.IsNullOrWhiteSpace(recipient)
            ? $"<p style='color:#999999; font-size:11px; margin:10px 0 0 0;'><a href='{EmailLayout.Encode(b.BaseUrl)}/api/newsletterapi/unsubscribe?token={Uri.EscapeDataString(_tokens.Create(recipient))}'>{EmailLayout.Encode(b.T("Unsubscribe", "সাবস্ক্রিপশন বাতিল করুন"))}</a></p>"
            : string.IsNullOrWhiteSpace(b.SupportEmail)
            ? ""
            : $"<p style='color:#999999; font-size:11px; margin:10px 0 0 0;'>{EmailLayout.Encode(b.T("To unsubscribe, please contact us at", "সাবস্ক্রিপশন বাতিল করতে যোগাযোগ করুন:"))} {EmailLayout.Encode(b.SupportEmail)}</p>";

        var body = $@"<div style='color:#555555;'>{htmlContent}</div>
        <p style='color:#666666; font-size:12px; margin-top:24px;'>{EmailLayout.Encode(b.T("You received this email because you subscribed to our newsletter.", "আপনি আমাদের নিউজলেটারে সাবস্ক্রাইব করেছেন বলে এই ইমেইলটি পেয়েছেন।"))}<br>
        <a href='{EmailLayout.Encode(b.BaseUrl)}'>{string.Join(" | ", contact)}</a></p>
        {unsubscribe}";

        return EmailLayout.Render(b, subject, body, b.BaseUrl + "/Property", b.T("Browse Properties", "প্রপার্টি দেখুন"));
    }

    private static readonly HashSet<string> AllowedSources = new(StringComparer.OrdinalIgnoreCase)
    {
        "website", "footer", "homepage", "blog", "popup", "property", "contact"
    };

    /// <summary>Only a short allow-listed source is stored; anything else is stored as "website".</summary>
    internal static string NormalizeSource(string? source) =>
        !string.IsNullOrWhiteSpace(source) && source.Length <= 20 && AllowedSources.Contains(source.Trim())
            ? source.Trim().ToLowerInvariant()
            : "website";

    public async Task<(bool Success, string Message)> SubscribeAsync(string email, string? source)
    {
        const string generic = "If the address is valid, we have sent a confirmation link to it.";
        var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedEmail.Length is 0 or > 256 || _tokens == null) return (true, generic);

        var existing = await _unitOfWork.NewsletterSubscribers.FirstOrDefaultAsync(s => s.Email == normalizedEmail);
        // Already subscribed: nothing to confirm and no e-mail is sent (the response is identical either way).
        if (existing is { IsActive: true }) return (true, generic);

        try
        {
            var b = EmailBrandView.From(_siteSettings);
            var link = $"{b.BaseUrl}/api/newsletterapi/confirm?token={Uri.EscapeDataString(_tokens.CreateConfirmation(normalizedEmail, NormalizeSource(source)))}";
            var subject = b.T("Confirm your newsletter subscription", "আপনার নিউজলেটার সাবস্ক্রিপশন নিশ্চিত করুন");
            var body = $"<p>{EmailLayout.Encode(b.T("Please confirm that you want to receive our newsletter. If you did not request this, ignore this email.", "নিউজলেটার পেতে চাইলে অনুগ্রহ করে নিশ্চিত করুন। আপনি অনুরোধ না করে থাকলে এই ইমেইলটি উপেক্ষা করুন।"))}</p>";
            await _emailService.SendEmailAsync(normalizedEmail, subject,
                EmailLayout.Render(b, subject, body, link, b.T("Confirm subscription", "সাবস্ক্রিপশন নিশ্চিত করুন")), true);
        }
        catch
        {
            // Delivery problems must not leak through the response.
        }
        return (true, generic);
    }

    public async Task<bool> ConfirmSubscriptionAsync(string email, string? source)
    {
        var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedEmail.Length is 0 or > 256) return false;

        var existing = await _unitOfWork.NewsletterSubscribers.FirstOrDefaultAsync(s => s.Email == normalizedEmail);
        if (existing != null)
        {
            if (existing.IsActive) return true;
            existing.IsActive = true;
            existing.UnsubscribedAt = null;
            existing.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.NewsletterSubscribers.UpdateAsync(existing);
            await _unitOfWork.SaveChangesAsync();
            return true;
        }

        await _unitOfWork.NewsletterSubscribers.AddAsync(new NewsletterSubscriber
        {
            Email = normalizedEmail,
            Source = NormalizeSource(source),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<(bool Success, string Message)> UnsubscribeAsync(string email)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();

        var subscriber = await _unitOfWork.NewsletterSubscribers
            .FirstOrDefaultAsync(s => s.Email == normalizedEmail);

        if (subscriber == null || !subscriber.IsActive)
        {
            return (true, "You have been unsubscribed successfully.");
        }

        subscriber.IsActive = false;
        subscriber.UnsubscribedAt = DateTime.UtcNow;
        subscriber.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.NewsletterSubscribers.UpdateAsync(subscriber);
        await _unitOfWork.SaveChangesAsync();

        return (true, "You have been unsubscribed successfully.");
    }
}
