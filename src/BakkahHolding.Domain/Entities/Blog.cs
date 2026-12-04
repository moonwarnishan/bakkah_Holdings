using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Blog : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Excerpt { get; set; }
    public string? Content { get; set; }
    // Bangla variants
    public string? TitleBn { get; set; }
    public string? ExcerptBn { get; set; }
    public string? ContentBn { get; set; }
    public bool IsRawHtml { get; set; }
    public string? FeaturedImage { get; set; }
    public string? Author { get; set; }
    public string? UserId { get; set; }
    public int ViewCount { get; set; }
    public bool IsPublished { get; set; }
    public bool IsFeatured { get; set; }
    public DateTime? PublishedAt { get; set; }

    public int? BlogCategoryId { get; set; }
    public virtual BlogCategory? BlogCategory { get; set; }

    // Navigation properties for tags
    public virtual ICollection<BlogPostTag> BlogPostTags { get; set; } = new List<BlogPostTag>();
}
