using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class FAQCategory : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }
    public string? Description { get; set; }
    public int Order { get; set; } = 0;
    public bool IsActive { get; set; } = true;

    // Navigation properties
    public virtual ICollection<FAQ> FAQs { get; set; } = new List<FAQ>();
}
