using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

/// <summary>
/// One email in the conversation about a contact-form message: either a reply an admin sent
/// (IsIncoming = false) or the visitor's answer picked up from the mailbox (IsIncoming = true).
/// </summary>
public class ContactReply : BaseEntity
{
    public int ContactId { get; set; }

    public bool IsIncoming { get; set; }

    [StringLength(300)]
    public string Subject { get; set; } = string.Empty;

    [Required]
    public string Message { get; set; } = string.Empty;

    [StringLength(256)]
    public string FromName { get; set; } = string.Empty;
    [StringLength(256)]
    public string FromEmail { get; set; } = string.Empty;
    [StringLength(256)]
    public string ToEmail { get; set; } = string.Empty;

    /// <summary>The admin who sent an outgoing reply.</summary>
    [StringLength(450)]
    public string? RepliedByUserId { get; set; }

    /// <summary>RFC 5322 Message-ID, used to thread replies and to never import the same email twice.</summary>
    [StringLength(500)]
    public string? EmailMessageId { get; set; }

    /// <summary>When the email was sent (outgoing) or dated by the sender (incoming).</summary>
    public DateTime MessageDate { get; set; } = DateTime.UtcNow;

    public virtual Contact? Contact { get; set; }
}
