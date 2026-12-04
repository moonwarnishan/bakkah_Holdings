using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>Admin-managed header / footer link. Footer columns are top-level items (no Url) with children.</summary>
public class MenuItem : BaseEntity
{
    public MenuLocation Location { get; set; } = MenuLocation.Header;
    public int? ParentId { get; set; }
    public virtual MenuItem? Parent { get; set; }
    public virtual ICollection<MenuItem> Children { get; set; } = new List<MenuItem>();

    [Required, StringLength(200)] public string LabelEn { get; set; } = string.Empty;
    [StringLength(200)] public string? LabelBn { get; set; }
    [StringLength(500)] public string? Url { get; set; }

    /// <summary>Only show to signed-in users.</summary>
    public bool RequiresAuth { get; set; }
    /// <summary>Only show when the user holds this permission key (null = everyone).</summary>
    [StringLength(100)] public string? PermissionKey { get; set; }
    public bool OpenInNewTab { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string Label(string? lang) => Bilingual.Pick(lang, LabelEn, LabelBn);
}
