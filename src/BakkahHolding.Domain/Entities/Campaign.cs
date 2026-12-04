using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Campaign : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }
    public string? Description { get; set; }
    public string? DescriptionBn { get; set; }
    public string Type { get; set; } = "Email"; // Email, SMS, Social, etc.
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public int? TargetAudience { get; set; } // Number of recipients
    public int SentCount { get; set; } = 0;
    public int OpenCount { get; set; } = 0;
    public int ClickCount { get; set; } = 0;
    public string? Status { get; set; } = "Draft"; // Draft, Scheduled, Running, Completed, Paused
}
