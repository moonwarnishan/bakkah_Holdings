using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Country : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameBn { get; set; }
    public string? Nationality { get; set; }
    public string? Code { get; set; }
    public int Order { get; set; } = 0;
    public bool IsDefault { get; set; } = false;
    public string? Image { get; set; }
    public bool IsActive { get; set; } = true;

    // Navigation properties
    public virtual ICollection<State> States { get; set; } = new List<State>();
    public virtual ICollection<City> Cities { get; set; } = new List<City>();
}
