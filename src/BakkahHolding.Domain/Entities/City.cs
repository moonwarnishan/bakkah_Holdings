using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class City : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }
    public int? StateId { get; set; }
    public int? CountryId { get; set; }
    public string? ZipCode { get; set; }
    public string? Slug { get; set; }
    public string? Image { get; set; }
    public int Order { get; set; } = 0;
    public bool IsDefault { get; set; } = false;
    public bool IsActive { get; set; } = true;

    // Navigation properties
    public virtual State? State { get; set; }
    public virtual Country? Country { get; set; }
}
