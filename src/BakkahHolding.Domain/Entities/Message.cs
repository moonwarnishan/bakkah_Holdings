using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Message : BaseEntity
{
    // Sender and Receiver
    public string SenderId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = string.Empty;

    public string ReceiverId { get; set; } = string.Empty;
    public string ReceiverName { get; set; } = string.Empty;
    public string ReceiverEmail { get; set; } = string.Empty;

    // Message content
    public string Subject { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;

    // Status
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }

    // For conversation threading
    public int? ParentMessageId { get; set; }
    public string? ConversationId { get; set; }

    // Optional: Related to a property
    public int? PropertyId { get; set; }

    // Navigation properties
    public virtual Message? ParentMessage { get; set; }
    public virtual ICollection<Message> Replies { get; set; } = new List<Message>();
    public virtual Property? Property { get; set; }
}
