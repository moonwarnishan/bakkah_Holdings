using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class UserMessageService : IUserMessageService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<UserMessageService> _logger;

    public UserMessageService(IUnitOfWork unitOfWork, ILogger<UserMessageService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<UserInboxResult> GetInboxAsync(string userId, string tab, int page, int pageSize)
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

        var unreadCount = await _unitOfWork.Messages.Query()
            .CountAsync(m => m.ReceiverId == userId && !m.IsRead && m.ParentMessageId == null);

        return new UserInboxResult
        {
            Messages = messages,
            TotalItems = totalItems,
            TotalPages = totalPages,
            UnreadCount = unreadCount
        };
    }

    public async Task<Message?> GetConversationAndMarkReadAsync(int id, string userId)
    {
        var message = await _unitOfWork.Messages.Query()
            .Include(m => m.Property)
            .Include(m => m.Replies.OrderBy(r => r.CreatedAt))
            .FirstOrDefaultAsync(m => m.Id == id &&
                (m.SenderId == userId || m.ReceiverId == userId));

        if (message == null) return null;

        // Mark as read if receiver
        if (message.ReceiverId == userId && !message.IsRead)
        {
            message.IsRead = true;
            message.ReadAt = DateTime.UtcNow;
            await _unitOfWork.SaveChangesAsync();
        }

        // Also mark replies as read
        var unreadReplies = message.Replies.Where(r => r.ReceiverId == userId && !r.IsRead);
        foreach (var reply in unreadReplies)
        {
            reply.IsRead = true;
            reply.ReadAt = DateTime.UtcNow;
        }
        await _unitOfWork.SaveChangesAsync();

        return message;
    }

    public async Task<UserMessageReplyResult> AddReplyAsync(int parentMessageId, string userId, string senderName, string senderEmail, string content)
    {
        var parentMessage = await _unitOfWork.Messages.Query()
            .FirstOrDefaultAsync(m => m.Id == parentMessageId &&
                (m.SenderId == userId || m.ReceiverId == userId));

        if (parentMessage == null)
        {
            return new UserMessageReplyResult { Success = false, ParentNotFound = true };
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return new UserMessageReplyResult { Success = false, ContentEmpty = true };
        }

        // Determine receiver (the other person in the conversation)
        var receiverId = parentMessage.SenderId == userId ? parentMessage.ReceiverId : parentMessage.SenderId;
        var receiverName = parentMessage.SenderId == userId ? parentMessage.ReceiverName : parentMessage.SenderName;
        var receiverEmail = parentMessage.SenderId == userId ? parentMessage.ReceiverEmail : parentMessage.SenderEmail;

        var reply = new Message
        {
            SenderId = userId,
            SenderName = senderName,
            SenderEmail = senderEmail,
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

        _logger.LogInformation("User {UserId} replied to message {MessageId}", userId, parentMessageId);

        return new UserMessageReplyResult { Success = true };
    }

    public async Task<Agent?> GetAgentByIdAsync(int agentId)
    {
        return await _unitOfWork.Agents.GetByIdAsync(agentId);
    }

    public async Task<Property?> GetPropertyAsync(int propertyId)
    {
        return await _unitOfWork.Properties.GetByIdAsync(propertyId);
    }

    public async Task<Property?> GetPropertyWithAgentAsync(int propertyId)
    {
        return await _unitOfWork.Properties.Query()
            .Include(p => p.Agent)
            .FirstOrDefaultAsync(p => p.Id == propertyId);
    }

    public async Task<int> SendMessagesAsync(MessageParticipant sender, IEnumerable<MessageParticipant> recipients, string subject, string content, int? propertyId)
    {
        var sentCount = 0;
        foreach (var recipient in recipients)
        {
            var conversationId = Guid.NewGuid().ToString();

            var message = new Message
            {
                SenderId = sender.Id,
                SenderName = sender.Name,
                SenderEmail = sender.Email,
                ReceiverId = recipient.Id,
                ReceiverName = recipient.Name,
                ReceiverEmail = recipient.Email,
                Subject = subject,
                Content = content,
                ConversationId = conversationId,
                PropertyId = propertyId
            };

            await _unitOfWork.Messages.AddAsync(message);
            sentCount++;
        }

        if (sentCount == 0) return 0;

        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation("User {UserId} sent message to {Count} recipient(s)", sender.Id, sentCount);

        return sentCount;
    }

    public async Task<bool> SoftDeleteMessageAsync(int id, string userId, string? deletedBy)
    {
        var message = await _unitOfWork.Messages.Query()
            .FirstOrDefaultAsync(m => m.Id == id &&
                (m.SenderId == userId || m.ReceiverId == userId));

        if (message == null) return false;

        message.IsDeleted = true;
        message.DeletedAt = DateTime.UtcNow;
        message.DeletedBy = deletedBy;
        await _unitOfWork.Messages.UpdateAsync(message);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation("User {UserId} deleted message {MessageId}", userId, id);

        return true;
    }
}
