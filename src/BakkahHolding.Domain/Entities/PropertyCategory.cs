using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class PropertyCategory : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }

    /// <summary>Name for the given language ("bn" falls back to English when no Bangla name is set).</summary>
    public string DisplayName(string? lang) => string.Equals(lang, "bn", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(NameBn) ? NameBn! : Name;
    public string? Slug { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<Property> Properties { get; set; } = new List<Property>();
}
