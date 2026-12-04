using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class PropertyMainType : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }

    /// <summary>Name for the given language ("bn" falls back to English when no Bangla name is set).</summary>
    public string DisplayName(string? lang) => string.Equals(lang, "bn", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(NameBn) ? NameBn! : Name;
    public string? Slug { get; set; }
    public string? Icon { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<PropertyType> SubTypes { get; set; } = new List<PropertyType>();
}
