namespace BakkahHolding.Application.DTOs;

public class PropertyFavoriteToggleResult
{
    public bool Success { get; set; }
    public bool IsFavorited { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class PropertyShareInfoDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public decimal Price { get; set; }
    public string? FeaturedImage { get; set; }
}

public class PropertyApiSearchItemDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public decimal Price { get; set; }
    public string? PriceLabel { get; set; }
    public bool IsNegotiable { get; set; }
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public decimal? Area { get; set; }
    public string? AreaUnit { get; set; }
    public string? FeaturedImage { get; set; }
    public bool IsFeatured { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? PropertyType { get; set; }
    public string? PropertyCategory { get; set; }
    public string? AgentName { get; set; }
    public string? AgentPhoto { get; set; }
}

public class PropertyApiSearchResultDto
{
    public List<PropertyApiSearchItemDto> Properties { get; set; } = new();
    public int TotalCount { get; set; }
    public int CurrentPage { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
}

/// <summary>Everything the side-by-side comparison shows for one property.</summary>
public class PropertyCompareDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? Image { get; set; }
    public decimal Price { get; set; }
    public string? PriceLabel { get; set; }
    public bool IsNegotiable { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Purpose { get; set; }
    public string? PropertyType { get; set; }
    public string? Area { get; set; }          // neighbourhood / city
    public string? District { get; set; }
    public string? Address { get; set; }
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public int? Parking { get; set; }
    public decimal? Size { get; set; }
    public string? SizeUnit { get; set; }
    public decimal? PricePerUnit { get; set; }
    /// <summary>"sqft"/"katha"/"bigha" when the listed price is a rate per that unit, otherwise null.</summary>
    public string? PriceUnit { get; set; }
    /// <summary>"month"/"year"/"day" for rent, null for sale.</summary>
    public string? PricePeriod { get; set; }
    /// <summary>Full price (or full rent for the period); rate x size for per-unit listings.</summary>
    public decimal? TotalPrice { get; set; }
    public decimal? PricePerSqft { get; set; }
    public decimal? SizeSqft { get; set; }
    public int? YearBuilt { get; set; }
    public List<string> Amenities { get; set; } = new();
    public bool IsFeatured { get; set; }
    public bool IsVerified { get; set; }
    public bool HasVideo { get; set; }
    public int PhotoCount { get; set; }
    public DateTime ListedOn { get; set; }
    public string? AgentName { get; set; }
    public string? AgentPhone { get; set; }
}
