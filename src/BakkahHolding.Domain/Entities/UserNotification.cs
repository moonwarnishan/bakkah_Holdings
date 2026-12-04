using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class UserNotification : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public NotificationType Type { get; set; } = NotificationType.Info;
    public string? ActionUrl { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
}

public enum NotificationType
{
    Info,
    Success,
    Warning,
    Error,
    AgentApplicationApproved,
    AgentApplicationRejected,
    PropertyApproved,
    PropertyRejected,
    PropertyFeedback
}
