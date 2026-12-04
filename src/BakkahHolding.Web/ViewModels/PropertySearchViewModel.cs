using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Web.ViewModels;

public class PropertySearchViewModel
{
    public string? Keyword { get; set; }
    public int? MainTypeId { get; set; }
    public int? TypeId { get; set; }
    public int? CategoryId { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public string? City { get; set; }
    public string? SortBy { get; set; }

    // Pagination
    public int CurrentPage { get; set; } = 1;
    public int PageSize { get; set; } = 12;
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }

    public IEnumerable<Property> Properties { get; set; } = new List<Property>();
    public IEnumerable<PropertyType> PropertyTypes { get; set; } = new List<PropertyType>();
    public IEnumerable<PropertyMainType> PropertyMainTypes { get; set; } = new List<PropertyMainType>();
    public IEnumerable<PropertyCategory> PropertyCategories { get; set; } = new List<PropertyCategory>();
}

public class PropertySearchResult
{
    public IEnumerable<Property> Properties { get; set; } = new List<Property>();
    public int TotalCount { get; set; }
}
