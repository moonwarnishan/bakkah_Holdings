using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Career : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Location { get; set; }
    public string? Salary { get; set; }
    public string? Description { get; set; }
    public string? Content { get; set; }
    // Bangla variants
    public string? NameBn { get; set; }
    public string? DescriptionBn { get; set; }
    public string? ContentBn { get; set; }
    public bool IsActive { get; set; } = true;
    public virtual ICollection<JobApplication> Applications { get; set; } = new List<JobApplication>();
}
