using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public enum SendReplyResult
{
    Success,
    ParentNotFound,
    EmptyContent
}

public interface IAgentMessageService
{
    Task<(List<Message> Messages, int TotalItems, int TotalPages, int UnreadCount)> GetMessagesAsync(string userId, string tab, int page, int pageSize);

    /// <summary>
    /// Fetches a message (with its property and ordered replies) scoped to the given user as
    /// either sender or receiver, marking it and any unread replies addressed to that user as read.
    /// </summary>
    Task<Message?> GetConversationAndMarkReadAsync(int id, string userId);

    Task<SendReplyResult> SendReplyAsync(int parentMessageId, string? content, string userId, string userName, string userEmail);

    Task<Message> SendMessageAsync(string subject, string content, string senderId, string senderName, string senderEmail,
        string receiverId, string receiverName, string receiverEmail, int? propertyId);

    /// <summary>
    /// Soft-deletes the message if it exists and the user is its sender or receiver. Returns false if not found/not owned.
    /// </summary>
    Task<bool> DeleteMessageAsync(int id, string userId, string? deletedBy);
}
