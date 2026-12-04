using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class PropertyType : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }

    /// <summary>Name for the given language ("bn" falls back to English when no Bangla name is set).</summary>
    public string DisplayName(string? lang) => string.Equals(lang, "bn", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(NameBn) ? NameBn! : Name;
    public string? Slug { get; set; }
    public string? Icon { get; set; }
    public bool IsActive { get; set; } = true;

    public int? PropertyMainTypeId { get; set; }
    public virtual PropertyMainType? PropertyMainType { get; set; }

    public virtual ICollection<Property> Properties { get; set; } = new List<Property>();
}
