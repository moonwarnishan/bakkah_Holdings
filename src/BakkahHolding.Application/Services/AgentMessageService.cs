using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class AgentMessageService : IAgentMessageService
{
    private readonly IUnitOfWork _unitOfWork;

    public AgentMessageService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<(List<Message> Messages, int TotalItems, int TotalPages, int UnreadCount)> GetMessagesAsync(string userId, string tab, int page, int pageSize)
    {
        IQueryable<Message> query;

        if (tab == "sent")
        {
            query = _unitOfWork.Messages.Query()
                .Where(m => m.SenderId == userId && m.ParentMessageId == null)
                .OrderByDescending(m => m.CreatedAt);
        }
        else // inbox
        {
            query = _unitOfWork.Messages.Query()
                .Where(m => m.ReceiverId == userId && m.ParentMessageId == null)
                .OrderByDescending(m => m.CreatedAt);
        }

        var totalItems = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var messages = await query
            .Include(m => m.Property)
            .Include(m => m.Replies)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var unreadCount = await _unitOfWork.Messages.CountAsync(m => m.ReceiverId == userId && !m.IsRead && m.ParentMessageId == null);

        return (messages, totalItems, totalPages, unreadCount);
    }

    public async Task<Message?> GetConversationAndMarkReadAsync(int id, string userId)
    {
        var message = await _unitOfWork.Messages.Query()
            .Include(m => m.Property)
            .Include(m => m.Replies.OrderBy(r => r.CreatedAt))
            .FirstOrDefaultAsync(m => m.Id == id && (m.SenderId == userId || m.ReceiverId == userId));

        if (message == null)
        {
            return null;
        }

        if (message.ReceiverId == userId && !message.IsRead)
        {
            message.IsRead = true;
            message.ReadAt = DateTime.UtcNow;
            await _unitOfWork.SaveChangesAsync();
        }

        var unreadReplies = message.Replies.Where(r => r.ReceiverId == userId && !r.IsRead);
        foreach (var reply in unreadReplies)
        {
            reply.IsRead = true;
            reply.ReadAt = DateTime.UtcNow;
        }
        await _unitOfWork.SaveChangesAsync();

        return message;
    }

    public async Task<SendReplyResult> SendReplyAsync(int parentMessageId, string? content, string userId, string userName, string userEmail)
    {
        var parentMessage = await _unitOfWork.Messages.FirstOrDefaultAsync(m => m.Id == parentMessageId &&
            (m.SenderId == userId || m.ReceiverId == userId));

        if (parentMessage == null)
        {
            return SendReplyResult.ParentNotFound;
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return SendReplyResult.EmptyContent;
        }

        var receiverId = parentMessage.SenderId == userId ? parentMessage.ReceiverId : parentMessage.SenderId;
        var receiverName = parentMessage.SenderId == userId ? parentMessage.ReceiverName : parentMessage.SenderName;
        var receiverEmail = parentMessage.SenderId == userId ? parentMessage.ReceiverEmail : parentMessage.SenderEmail;

        var reply = new Message
        {
            SenderId = userId,
            SenderName = userName,
            SenderEmail = userEmail,
            ReceiverId = receiverId,
            ReceiverName = receiverName,
            ReceiverEmail = receiverEmail,
            Subject = $"Re: {parentMessage.Subject}",
            Content = content,
            ParentMessageId = parentMessageId,
            ConversationId = parentMessage.ConversationId ?? parentMessage.Id.ToString(),
            PropertyId = parentMessage.PropertyId
        };

        await _unitOfWork.Messages.AddAsync(reply);
        await _unitOfWork.SaveChangesAsync();

        return SendReplyResult.Success;
    }

    public async Task<Message> SendMessageAsync(string subject, string content, string senderId, string senderName, string senderEmail,
        string receiverId, string receiverName, string receiverEmail, int? propertyId)
    {
        var conversationId = Guid.NewGuid().ToString();

        var message = new Message
        {
            SenderId = senderId,
            SenderName = senderName,
            SenderEmail = senderEmail,
            ReceiverId = receiverId,
            ReceiverName = receiverName,
            ReceiverEmail = receiverEmail,
            Subject = subject,
            Content = content,
            ConversationId = conversationId,
            PropertyId = propertyId
        };

        await _unitOfWork.Messages.AddAsync(message);
        await _unitOfWork.SaveChangesAsync();

        return message;
    }

    public async Task<bool> DeleteMessageAsync(int id, string userId, string? deletedBy)
    {
        var message = await _unitOfWork.Messages.FirstOrDefaultAsync(m => m.Id == id &&
            (m.SenderId == userId || m.ReceiverId == userId));

        if (message == null)
        {
            return false;
        }

        message.IsDeleted = true;
        message.DeletedAt = DateTime.UtcNow;
        message.DeletedBy = deletedBy;
        await _unitOfWork.SaveChangesAsync();

        return true;
    }
}
