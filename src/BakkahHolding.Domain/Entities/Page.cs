using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public enum PageTemplate
{
    Default = 0,
    FullWidth = 1,
    NoLayout = 2
}

public class Page : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Content { get; set; }
    public string? Description { get; set; }
    public string? Image { get; set; }
    public PageTemplate Template { get; set; } = PageTemplate.Default;
    public string? MetaTitle { get; set; }
    public string? MetaDescription { get; set; }
    // Bangla variants (Bn). English stays in the un-suffixed columns.
    public string? TitleBn { get; set; }
    public string? ContentBn { get; set; }
    public string? DescriptionBn { get; set; }
    public string? MetaTitleBn { get; set; }
    public string? MetaDescriptionBn { get; set; }
    public string? UserId { get; set; }
    public bool IsActive { get; set; } = true;
}
