using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface INewsletterSubscriberService
{
    Task<SubscribersPageResult> GetSubscribersAsync(string? search, string? status, int page, int pageSize);
    Task<NewsletterSubscriber?> DeleteSubscriberAsync(int id, string deletedBy);
    Task<NewsletterSubscriber?> ToggleStatusAsync(int id);
    Task<int> DeleteSelectedAsync(List<int> ids, string deletedBy);
    Task<List<string>> GetActiveSubscriberEmailsAsync();
    Task<int> GetActiveSubscriberCountAsync();
    Task<BulkEmailResult> SendBulkEmailAsync(string subject, string content);
    Task<bool> SendTestEmailAsync(string testEmail, string subject, string content);

    // Public subscribe/unsubscribe flow
    /// <summary>
    /// Step 1 of double opt-in: e-mails a signed confirmation link. Never creates or re-activates a subscriber by itself and
    /// always returns the same outcome, so the caller cannot learn whether an address is already on the list.
    /// </summary>
    Task<(bool Success, string Message)> SubscribeAsync(string email, string? source);

    /// <summary>Step 2: called only after a confirmation token was validated. Creates or re-activates the subscriber.</summary>
    Task<bool> ConfirmSubscriptionAsync(string email, string? source);
    Task<(bool Success, string Message)> UnsubscribeAsync(string email);
}

public class SubscribersPageResult
{
    public List<NewsletterSubscriber> Subscribers { get; set; } = new();
    public int TotalItems { get; set; }
    public int TotalPages { get; set; }
    public int TotalActive { get; set; }
    public int TotalUnsubscribed { get; set; }
}

public class BulkEmailResult
{
    public int SuccessCount { get; set; }
    public int FailCount { get; set; }
}
