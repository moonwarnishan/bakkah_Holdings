using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Contact : BaseEntity
{
    [Required(ErrorMessage = "val.name.is.required")]
    [StringLength(200, ErrorMessage = "val.name.cannot.exceed.200.characters")]
    public string Name { get; set; } = string.Empty;
    [Required(ErrorMessage = "val.email.is.required")]
    [EmailAddress(ErrorMessage = "val.invalid.email.address")]
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    [StringLength(300, ErrorMessage = "val.subject.cannot.exceed.300.characters")]
    public string? Subject { get; set; }
    [Required(ErrorMessage = "val.message.is.required")]
    [StringLength(5000, ErrorMessage = "val.message.cannot.exceed.5000.characters")]
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }

    // Foreign keys
    public int? PropertyId { get; set; }
    public int? AgentId { get; set; }

    // Navigation properties
    public virtual Property? Property { get; set; }
    public virtual Agent? Agent { get; set; }
    public virtual ICollection<ContactReply> Replies { get; set; } = new List<ContactReply>();
}
