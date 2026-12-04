using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class MediaFolder : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public int? ParentId { get; set; }
    public string? UserId { get; set; }

    // Navigation properties
    public virtual MediaFolder? Parent { get; set; }
    public virtual ICollection<MediaFolder> Children { get; set; } = new List<MediaFolder>();
    public virtual ICollection<MediaFile> Files { get; set; } = new List<MediaFile>();
}
