using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Testimonial : BaseEntity
{
    [Required(ErrorMessage = "val.name.is.required")]
    [StringLength(200, ErrorMessage = "val.name.cannot.exceed.200.characters")]
    public string Name { get; set; } = string.Empty;
    [StringLength(200)]
    public string? Position { get; set; }
    [StringLength(200)]
    public string? Company { get; set; }
    public string? Photo { get; set; }
    [Required(ErrorMessage = "val.content.is.required")]
    [StringLength(2000, ErrorMessage = "val.content.cannot.exceed.2000.characters")]
    public string Content { get; set; } = string.Empty;
    public string? ContentBn { get; set; }
    public string? PositionBn { get; set; }
    [Range(1, 5, ErrorMessage = "val.rating.must.be.between.1.and.5")]
    public int Rating { get; set; } = 5;
    public bool IsActive { get; set; } = true;
}
