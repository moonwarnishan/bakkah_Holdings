using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Project : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Description { get; set; }
    // Bangla variants
    public string? TitleBn { get; set; }
    public string? DescriptionBn { get; set; }
    public string? Location { get; set; }
    public string? FeaturedImage { get; set; }
    public string? Status { get; set; }
    public DateTime? CompletionDate { get; set; }
    public int? TotalUnits { get; set; }
    public bool IsFeatured { get; set; }
    public bool IsActive { get; set; } = true;
}
