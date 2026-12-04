using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// Property management for an agent acting on their own listings (Agent area). Kept separate
/// from IPropertyService (public catalog) and any admin property service so the three
/// role-scoped concerns don't collide.
/// </summary>
public interface IAgentPropertyService
{
    /// <summary>
    /// Finds the Agent profile linked to the given user's email (ignoring soft-delete/query
    /// filters, as the original controller did), auto-creating one with a unique slug if it
    /// doesn't exist yet. Handles the race where a concurrent request creates the same profile
    /// first. WasCreated is true only when this call itself created the profile.
    /// </summary>
    Task<(Agent? Agent, bool WasCreated)> GetOrCreateAgentProfileAsync(string? firstName, string? lastName, string? email, string? phone);

    Task<(int Limit, int Count, bool CanAdd)> GetPropertyLimitInfoAsync(int agentId);

    Task<(List<Property> Properties, int TotalItems, int TotalPages)> GetAgentPropertiesAsync(int agentId, string? search, int? typeId, int page, int pageSize);

    Task<Property?> GetPropertyForEditAsync(int id, int agentId);

    /// <summary>
    /// Ownership check used before applying an Edit POST, so a not-found/not-owned property is
    /// caught even when the posted model fails validation (mirrors the original controller,
    /// which looked the property up before checking ModelState).
    /// </summary>
    Task<bool> PropertyExistsForAgentAsync(int id, int agentId);

    Task<Property> CreatePropertyAsync(Property property, int agentId, string? createdByUserId, IFormFile? featuredImage, List<IFormFile>? galleryImages);

    /// <summary>
    /// Updates the property if it exists and belongs to the agent. Returns false if not found/not owned.
    /// </summary>
    Task<bool> UpdatePropertyAsync(int id, int agentId, Property updated, IFormFile? featuredImage);

    /// <summary>
    /// Soft-deletes the property if it exists and belongs to the agent. Returns the deleted
    /// property (for logging) or null if not found/not owned.
    /// </summary>
    Task<Property?> DeletePropertyAsync(int id, int agentId, string? deletedBy);

    /// <summary>
    /// Toggles IsActive if the property exists and belongs to the agent. No-ops otherwise.
    /// </summary>
    Task ToggleActiveAsync(int id, int agentId);

    Task<AgentGalleryUploadResult> UploadGalleryImagesAsync(int propertyId, int? agentId, List<IFormFile> images);

    Task<bool> DeleteGalleryImageAsync(int imageId, int? agentId, string? deletedBy);

    Task<(bool Success, bool IsFeatured)> ToggleImageFeaturedAsync(int imageId, int? agentId);
}

public class AgentGalleryUploadResult
{
    public bool Success { get; set; }
    public List<UploadedImageInfo> Images { get; set; } = new();
    public string Message { get; set; } = string.Empty;
}

public class UploadedImageInfo
{
    public int Id { get; set; }
    public string Path { get; set; } = string.Empty;
}
