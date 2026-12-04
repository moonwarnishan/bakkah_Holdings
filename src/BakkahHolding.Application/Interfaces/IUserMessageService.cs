using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

// End user's own inbox/outbox, built on the Message entity.
public interface IUserMessageService
{
    Task<UserInboxResult> GetInboxAsync(string userId, string tab, int page, int pageSize);

    // Fetches a conversation the user is a participant in (as sender or receiver) and,
    // if the caller is the receiver, marks the message and any unread replies as read.
    Task<Message?> GetConversationAndMarkReadAsync(int id, string userId);

    Task<UserMessageReplyResult> AddReplyAsync(int parentMessageId, string userId, string senderName, string senderEmail, string content);

    Task<Agent?> GetAgentByIdAsync(int agentId);

    Task<Property?> GetPropertyAsync(int propertyId);

    Task<Property?> GetPropertyWithAgentAsync(int propertyId);

    Task<int> SendMessagesAsync(MessageParticipant sender, IEnumerable<MessageParticipant> recipients, string subject, string content, int? propertyId);

    Task<bool> SoftDeleteMessageAsync(int id, string userId, string? deletedBy);
}

public class UserInboxResult
{
    public List<Message> Messages { get; set; } = new();
    public int TotalItems { get; set; }
    public int TotalPages { get; set; }
    public int UnreadCount { get; set; }
}

public class UserMessageReplyResult
{
    public bool Success { get; set; }
    public bool ParentNotFound { get; set; }
    public bool ContentEmpty { get; set; }
}

public class MessageParticipant
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}
