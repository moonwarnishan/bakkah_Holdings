using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Setting : BaseEntity
{
    public string Key { get; set; } = string.Empty;
    public string? Value { get; set; }
    public string? Group { get; set; }
}
