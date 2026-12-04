using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public enum ConsultStatus
{
    Unread = 0,
    Read = 1,
    Replied = 2
}

public class Consult : BaseEntity
{
    [Required(ErrorMessage = "val.name.is.required")]
    [StringLength(200, ErrorMessage = "val.name.cannot.exceed.200.characters")]
    public string Name { get; set; } = string.Empty;
    [Required(ErrorMessage = "val.email.is.required")]
    [EmailAddress(ErrorMessage = "val.invalid.email.address")]
    public string Email { get; set; } = string.Empty;
    [StringLength(20)]
    public string? Phone { get; set; }
    [StringLength(2000)]
    public string? Content { get; set; }
    public int? ProjectId { get; set; }
    public int? PropertyId { get; set; }
    public string? IpAddress { get; set; }
    public ConsultStatus Status { get; set; } = ConsultStatus.Unread;

    // Navigation properties
    public virtual Project? Project { get; set; }
    public virtual Property? Property { get; set; }
}
