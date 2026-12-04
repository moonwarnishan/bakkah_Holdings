using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class FavoriteProperty : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public int PropertyId { get; set; }

    public virtual Property? Property { get; set; }
}
