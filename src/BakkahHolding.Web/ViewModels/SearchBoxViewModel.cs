using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Web.ViewModels;

public class SearchBoxViewModel
{
    public IEnumerable<PropertyMainType> PropertyMainTypes { get; set; } = new List<PropertyMainType>();
    public IEnumerable<PropertyType> PropertyTypes { get; set; } = new List<PropertyType>();
}
