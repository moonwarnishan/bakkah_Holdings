using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class BlogTag : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }
    public string? Slug { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    // Navigation properties - many-to-many with Blog
    public virtual ICollection<BlogPostTag> BlogPostTags { get; set; } = new List<BlogPostTag>();
}

// Join table for Blog-Tag many-to-many relationship
public class BlogPostTag
{
    public int BlogId { get; set; }
    public int TagId { get; set; }

    public virtual Blog? Blog { get; set; }
    public virtual BlogTag? Tag { get; set; }
}
