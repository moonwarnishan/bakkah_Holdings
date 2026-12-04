using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class FeaturedArea : BaseEntity
{
    [Required(ErrorMessage = "val.name.is.required")]
    [StringLength(200, ErrorMessage = "val.name.cannot.exceed.200.characters")]
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Image { get; set; }
    public string? Description { get; set; }
    public string? NameBn { get; set; }
    public string? DescriptionBn { get; set; }
    public int PropertyCount { get; set; } = 0;
    public int DisplayOrder { get; set; } = 0;
    public bool IsActive { get; set; } = true;
}
