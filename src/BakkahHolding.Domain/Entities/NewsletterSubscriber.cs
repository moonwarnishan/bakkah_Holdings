using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class NewsletterSubscriber : BaseEntity
{
    public string Email { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime? UnsubscribedAt { get; set; }
    public string? Source { get; set; } // Where they subscribed from (e.g., "blog", "footer", "homepage")
}
