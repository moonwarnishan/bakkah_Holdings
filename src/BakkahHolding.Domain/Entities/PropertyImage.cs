using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class PropertyImage : BaseEntity
{
    public string ImagePath { get; set; } = string.Empty;
    public string? Caption { get; set; }
    public int SortOrder { get; set; }
    public bool IsFeatured { get; set; }

    public int PropertyId { get; set; }
    public virtual Property Property { get; set; } = null!;
}
