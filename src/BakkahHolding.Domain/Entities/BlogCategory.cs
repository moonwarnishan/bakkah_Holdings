using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class BlogCategory : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }
    public string? Slug { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<Blog> Blogs { get; set; } = new List<Blog>();
}
