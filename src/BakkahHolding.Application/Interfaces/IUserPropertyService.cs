using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

// End users submitting/managing their own property listings. Distinct from the admin-side
// property CRUD in IPropertyService/PropertyService.
public interface IUserPropertyService
{
    // Finds (or auto-creates, on first listing) the Agent profile backing this user's
    // property listings. Returns AgentId == null when the profile could not be resolved.
    Task<AgentProfileResult> EnsureAgentProfileAsync(string userId, string? email, string firstName, string lastName, string? phoneNumber);

    Task<PropertyLimitInfo> GetPropertyLimitInfoAsync(int agentId);

    Task<(List<Property> Properties, int TotalCount)> GetUserPropertiesAsync(int agentId, string? search, int? typeId, int page, int pageSize);

    Task<List<PropertyType>> GetAllPropertyTypesAsync();
    Task<List<PropertyMainType>> GetActivePropertyMainTypesAsync();
    Task<List<PropertyType>> GetActivePropertyTypesAsync();
    Task<List<PropertyCategory>> GetAllPropertyCategoriesAsync();
    Task<List<Country>> GetActiveCountriesAsync();
    Task<List<State>> GetStatesByCountryAsync(int countryId);
    Task<List<City>> GetCitiesByStateAsync(int stateId);

    Task<Property?> GetPropertyForEditAsync(int id, int agentId);

    Task<bool> UserOwnsPropertyAsync(int id, int agentId);

    Task<Property> CreatePropertyAsync(Property property, int agentId, string? creatorUserId, IFormFile? featuredImage, List<IFormFile>? galleryImages);

    Task<Property?> UpdatePropertyAsync(int id, int agentId, Property updated, IFormFile? featuredImage);

    Task<Property?> SoftDeletePropertyAsync(int id, int agentId, string? deletedBy);

    Task<GalleryUploadResult> UploadGalleryImagesAsync(int propertyId, int? agentId, List<IFormFile> images);

    Task<bool> DeleteGalleryImageAsync(int imageId, int? agentId, string? deletedBy);

    // Returns null when the image wasn't found/owned; otherwise the new IsFeatured value.
    Task<bool?> ToggleImageFeaturedAsync(int imageId, int? agentId);
}

public class AgentProfileResult
{
    public int? AgentId { get; set; }
    public bool IsNewlyCreated { get; set; }
}

public class PropertyLimitInfo
{
    public int Limit { get; set; }
    public int Count { get; set; }
    public bool CanAdd { get; set; }
}

public class GalleryUploadResult
{
    public bool PropertyFound { get; set; }
    public List<PropertyImage> UploadedImages { get; set; } = new();
}
