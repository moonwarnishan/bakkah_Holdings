using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class MediaFile : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? MimeType { get; set; }
    public string? Type { get; set; }
    public long Size { get; set; }
    public string Url { get; set; } = string.Empty;
    public string? Alt { get; set; }
    public int? FolderId { get; set; }
    public string? UserId { get; set; }
    public string Visibility { get; set; } = "public";

    // Navigation properties
    public virtual MediaFolder? Folder { get; set; }
}
