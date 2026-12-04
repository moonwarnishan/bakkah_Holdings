using Microsoft.AspNetCore.Http;
using BakkahHolding.Application.DTOs;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IPropertyService
{
    Task<IEnumerable<Property>> GetAllPropertiesAsync();
    Task<IEnumerable<Property>> GetFeaturedPropertiesAsync(int count = 6);
    Task<IEnumerable<Property>> GetLatestPropertiesAsync(int count = 6);
    Task<Property?> GetPropertyByIdAsync(int id);
    Task<Property?> GetPropertyBySlugAsync(string slug);
    Task<IEnumerable<Property>> SearchPropertiesAsync(
        string? keyword = null,
        int? typeId = null,
        int? categoryId = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        int? bedrooms = null,
        int? bathrooms = null,
        string? city = null);
    Task<(IEnumerable<Property> Properties, int TotalCount)> SearchPropertiesWithPaginationAsync(
        string? keyword = null,
        int? mainTypeId = null,
        int? typeId = null,
        int? categoryId = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        int? bedrooms = null,
        int? bathrooms = null,
        string? city = null,
        string? sortBy = null,
        int page = 1,
        int pageSize = 12);
    Task<IEnumerable<Property>> GetSimilarPropertiesAsync(int excludeId, string? city, int? propertyTypeId, int? propertyCategoryId, int count = 3);
    Task<IEnumerable<Property>> GetPropertiesByAgentAsync(int agentId);
    Task<int> GetPropertyCountAsync();

    // --- Admin ---

    Task<(IEnumerable<Property> Properties, int TotalItems, int TotalPages)> GetAdminPagedAsync(
        string? search, int? typeId, int? categoryId, int page, int pageSize);

    Task<Property> CreateAdminPropertyAsync(Property property, IFormFile? featuredImage, List<IFormFile>? galleryImages, string? createdByUserId);

    Task<Property?> GetPropertyForEditAsync(int id);

    Task<bool> UpdateAdminPropertyAsync(int id, Property property, IFormFile? featuredImage);

    Task<bool> SoftDeletePropertyAsync(int id, string? deletedBy);

    Task<bool> ToggleFeaturedAsync(int id);

    Task<bool> ToggleActiveAsync(int id);

    Task<(bool Found, List<PropertyGalleryImageResult> Images)> UploadGalleryImagesAsync(int propertyId, List<IFormFile> images);

    Task<bool> SoftDeleteGalleryImageAsync(int imageId, string? deletedBy);

    Task<(bool Found, bool IsFeatured)> ToggleImageFeaturedAsync(int imageId);

    Task ReorderGalleryImagesAsync(int propertyId, List<int> imageIds);

    Task<PropertyDropdownData> GetDropdownDataAsync(int? countryId, int? stateId);

    // Public API endpoints (favorites, share info, search)
    Task<PropertyFavoriteToggleResult> ToggleFavoriteAsync(string userId, int propertyId);
    Task<bool> IsFavoritedAsync(string userId, int propertyId);
    Task<IEnumerable<int>> GetFavoritePropertyIdsAsync(string userId);
    Task<PropertyShareInfoDto?> GetShareInfoAsync(int propertyId);
    Task<PropertyApiSearchResultDto> SearchPropertiesForApiAsync(
        string? keyword = null,
        int? mainTypeId = null,
        int? typeId = null,
        int? categoryId = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        int? bedrooms = null,
        int? bathrooms = null,
        string? city = null,
        string? sortBy = null,
        int page = 1,
        int pageSize = 12);

    /// <summary>Published properties (max 4) with every field the comparison table needs.</summary>
    Task<List<BakkahHolding.Application.DTOs.PropertyCompareDto>> GetCompareAsync(IEnumerable<int> ids);
}

public class PropertyGalleryImageResult
{
    public int Id { get; set; }
    public string? Path { get; set; }
    public bool IsFeatured { get; set; }
}

public class PropertyDropdownData
{
    public IEnumerable<PropertyMainType> PropertyMainTypes { get; set; } = Enumerable.Empty<PropertyMainType>();
    public IEnumerable<PropertyType> PropertyTypes { get; set; } = Enumerable.Empty<PropertyType>();
    public IEnumerable<PropertyCategory> PropertyCategories { get; set; } = Enumerable.Empty<PropertyCategory>();
    public IEnumerable<Agent> Agents { get; set; } = Enumerable.Empty<Agent>();
    public IEnumerable<Country> Countries { get; set; } = Enumerable.Empty<Country>();
    public IEnumerable<State> States { get; set; } = Enumerable.Empty<State>();
    public IEnumerable<City> Cities { get; set; } = Enumerable.Empty<City>();
}
