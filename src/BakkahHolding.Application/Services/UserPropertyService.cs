using BakkahHolding.Application.Common;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class UserPropertyService : IUserPropertyService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IImageService _imageService;
    private readonly ILogger<UserPropertyService> _logger;

    private readonly IPropertyStatusGuard? _statusGuard;

    public UserPropertyService(IUnitOfWork unitOfWork, IImageService imageService, ILogger<UserPropertyService> logger, IPropertyStatusGuard? statusGuard = null)
    {
        _unitOfWork = unitOfWork;
        _imageService = imageService;
        _logger = logger;
        _statusGuard = statusGuard;
    }

    public async Task<AgentProfileResult> EnsureAgentProfileAsync(string userId, string? email, string firstName, string lastName, string? phoneNumber)
    {
        // Check if user already has an agent profile (include soft-deleted to avoid duplicate slug)
        var agent = await _unitOfWork.Agents.QueryIgnoreFilters().FirstOrDefaultAsync(a => a.Email == email && !a.IsDeleted);

        if (agent != null)
        {
            return new AgentProfileResult { AgentId = agent.Id, IsNewlyCreated = false };
        }

        // Auto-create agent profile for user to list properties
        _logger.LogInformation("Creating agent profile for user {UserId} with email {Email}", userId, email);
        try
        {
            agent = new Agent
            {
                Name = $"{firstName} {lastName}".Trim(),
                Email = email ?? "",
                Phone = phoneNumber ?? "",
                Slug = await GenerateUniqueAgentSlugAsync($"{firstName} {lastName}"),
                IsActive = true,
                Bio = BakkahHolding.Application.Common.PublicAgentFilter.OwnerProfileBio   // owner, not an agent: kept out of agent lists
            };
            await _unitOfWork.Agents.AddAsync(agent);
            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Agent profile created with ID {AgentId} for user {UserId}", agent.Id, userId);
            return new AgentProfileResult { AgentId = agent.Id, IsNewlyCreated = true };
        }
        catch (DbUpdateException)
        {
            // Concurrent creation — clear the failed tracked entity and re-fetch the profile
            // that was just created by another request.
            _unitOfWork.ClearTracking();
            agent = await _unitOfWork.Agents.QueryIgnoreFilters().FirstOrDefaultAsync(a => a.Email == email && !a.IsDeleted);
            _logger.LogWarning("Concurrent agent profile creation detected for user {UserId}; re-fetched profile {AgentId}", userId, agent?.Id);
            return new AgentProfileResult { AgentId = agent?.Id, IsNewlyCreated = false };
        }
    }

    public async Task<PropertyLimitInfo> GetPropertyLimitInfoAsync(int agentId)
    {
        var limit = await GetUserPropertyLimitAsync();
        var count = await _unitOfWork.Properties.CountAsync(p => p.AgentId == agentId && !p.IsDeleted);
        // 0 means unlimited
        var canAdd = limit == 0 || count < limit;
        return new PropertyLimitInfo { Limit = limit, Count = count, CanAdd = canAdd };
    }

    private async Task<int> GetUserPropertyLimitAsync()
    {
        var setting = await _unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == "user_property_limit");
        if (setting != null && int.TryParse(setting.Value, out var limit))
        {
            return limit;
        }
        return 3; // Default limit
    }

    public async Task<(List<Property> Properties, int TotalCount)> GetUserPropertiesAsync(int agentId, string? search, int? typeId, int page, int pageSize)
    {
        var query = _unitOfWork.Properties.Query()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Where(p => p.AgentId == agentId)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(p => p.Title.Contains(search) || (p.Address != null && p.Address.Contains(search)));
        }

        if (typeId.HasValue)
        {
            query = query.Where(p => p.PropertyTypeId == typeId);
        }

        var totalItems = await query.CountAsync();

        var properties = await query
            .OrderByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (properties, totalItems);
    }

    public async Task<List<PropertyType>> GetAllPropertyTypesAsync()
    {
        return (await _unitOfWork.PropertyTypes.GetAllAsync()).ToList();
    }

    public async Task<List<PropertyMainType>> GetActivePropertyMainTypesAsync()
    {
        return await _unitOfWork.PropertyMainTypes.Query()
            .Where(m => m.IsActive)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .ToListAsync();
    }

    public async Task<List<PropertyType>> GetActivePropertyTypesAsync()
    {
        return await _unitOfWork.PropertyTypes.Query()
            .Where(t => t.IsActive)
            .OrderBy(t => t.Name)
            .ToListAsync();
    }

    public async Task<List<PropertyCategory>> GetAllPropertyCategoriesAsync()
    {
        return (await _unitOfWork.PropertyCategories.GetAllAsync()).ToList();
    }

    public async Task<List<Country>> GetActiveCountriesAsync()
    {
        return await _unitOfWork.Countries.Query()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync();
    }

    public async Task<List<State>> GetStatesByCountryAsync(int countryId)
    {
        return await _unitOfWork.States.Query()
            .Where(s => s.CountryId == countryId && s.IsActive)
            .OrderBy(s => s.Name)
            .ToListAsync();
    }

    public async Task<List<City>> GetCitiesByStateAsync(int stateId)
    {
        return await _unitOfWork.Cities.Query()
            .Where(c => c.StateId == stateId && c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync();
    }

    public async Task<Property?> GetPropertyForEditAsync(int id, int agentId)
    {
        return await _unitOfWork.Properties.Query()
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Id == id && p.AgentId == agentId);
    }

    public async Task<bool> UserOwnsPropertyAsync(int id, int agentId)
    {
        return await _unitOfWork.Properties.AnyAsync(p => p.Id == id && p.AgentId == agentId);
    }

    public async Task<Property> CreatePropertyAsync(Property property, int agentId, string? creatorUserId, IFormFile? featuredImage, List<IFormFile>? galleryImages)
    {
        property.AgentId = agentId;
        property.Status = BakkahHolding.Domain.Entities.PropertyStatus.Available; // status is driven by bookings and leases, never by the form
        property.Slug = await GenerateUniqueSlugAsync(property.Title);

        // Check if auto-approve is enabled
        var autoApprove = await _unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == "auto_approve_user_properties");
        property.IsActive = autoApprove?.Value?.ToLower() == "true";
        property.IsVerified = false; // User properties need admin verification
        property.CreatedByUserId = creatorUserId;

        // The whole entity is model-bound from the form, so anything an attacker adds to the POST
        // arrives here. Promotion flags and admin fields are admin-only: never take them from users.
        property.IsFeatured = false;
        property.IsPremiumListing = false;
        property.IsPrimeLocation = false;
        property.AdminFeedback = null;
        property.VideoUrl = SafeUrl.HttpOrNull(property.VideoUrl);
        property.VirtualTourUrl = SafeUrl.HttpOrNull(property.VirtualTourUrl);

        if (featuredImage != null)
        {
            property.FeaturedImage = await SaveImageAsync(featuredImage, "properties");
        }

        // Pre-upload gallery images before opening transaction
        var galleryImagePaths = new List<string>();
        if (galleryImages != null)
        {
            foreach (var image in galleryImages)
            {
                if (image.Length > 0)
                    galleryImagePaths.Add(await SaveImageAsync(image, "properties"));
            }
        }

        // Executed through the EF execution strategy: required now that the DbContext retries
        // transient failures (a bare BeginTransaction would throw InvalidOperationException).
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            await _unitOfWork.Properties.AddAsync(property);
            await _unitOfWork.SaveChangesAsync();

            var sortOrder = 0;
            foreach (var imagePath in galleryImagePaths)
            {
                if (string.IsNullOrEmpty(imagePath)) continue;

                await _unitOfWork.PropertyImages.AddAsync(new PropertyImage
                {
                    PropertyId = property.Id,
                    ImagePath = imagePath,
                    SortOrder = ++sortOrder,
                    IsFeatured = false
                });
            }
            if (galleryImagePaths.Count > 0)
                await _unitOfWork.SaveChangesAsync();
        });

        _logger.LogInformation("User created property: {PropertyId} - {Title} with {ImageCount} gallery images",
            property.Id, property.Title, galleryImages?.Count ?? 0);

        return property;
    }

    public async Task<Property?> UpdatePropertyAsync(int id, int agentId, Property updated, IFormFile? featuredImage)
    {
        var existingProperty = await _unitOfWork.Properties.FirstOrDefaultAsync(p => p.Id == id && p.AgentId == agentId);

        if (existingProperty == null) return null;

        existingProperty.Title = updated.Title;
        existingProperty.TitleBn = updated.TitleBn;
        existingProperty.DescriptionBn = updated.DescriptionBn;
        existingProperty.Slug = await GenerateUniqueSlugAsync(updated.Title, existingProperty.Id);
        existingProperty.Description = updated.Description;
        existingProperty.Price = updated.Price;
        existingProperty.PriceLabel = updated.PriceLabel;
        existingProperty.Address = updated.Address;
        existingProperty.City = updated.City;
        existingProperty.State = updated.State;
        existingProperty.ZipCode = updated.ZipCode;
        existingProperty.Country = updated.Country;
        existingProperty.Latitude = updated.Latitude;
        existingProperty.Longitude = updated.Longitude;
        existingProperty.Bedrooms = updated.Bedrooms;
        existingProperty.Bathrooms = updated.Bathrooms;
        existingProperty.Garages = updated.Garages;
        existingProperty.Area = updated.Area;
        existingProperty.AreaUnit = updated.AreaUnit;
        existingProperty.YearBuilt = updated.YearBuilt;
        existingProperty.Facilities = updated.Facilities;
        existingProperty.IsNegotiable = updated.IsNegotiable;
        existingProperty.PropertyTypeId = updated.PropertyTypeId;
        existingProperty.PropertyCategoryId = updated.PropertyCategoryId;

        if (featuredImage != null)
        {
            existingProperty.FeaturedImage = await SaveImageAsync(featuredImage, "properties");
        }

        await _unitOfWork.Properties.UpdateAsync(existingProperty);
        await _unitOfWork.SaveChangesAsync();

        return existingProperty;
    }

    public async Task<Property?> SoftDeletePropertyAsync(int id, int agentId, string? deletedBy)
    {
        var property = await _unitOfWork.Properties.FirstOrDefaultAsync(p => p.Id == id && p.AgentId == agentId);

        if (property == null) return null;

        if (_statusGuard != null && await _statusGuard.IsStatusDrivenAsync(property.Id))
            throw new PropertyLockedException(property.Id);

        property.IsDeleted = true;
        property.DeletedAt = DateTime.UtcNow;
        property.DeletedBy = deletedBy;
        await _unitOfWork.Properties.UpdateAsync(property);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation("User deleted property: {PropertyId} - {Title}", id, property.Title);

        return property;
    }

    public async Task<GalleryUploadResult> UploadGalleryImagesAsync(int propertyId, int? agentId, List<IFormFile> images)
    {
        var property = await _unitOfWork.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.AgentId == agentId);

        if (property == null) return new GalleryUploadResult { PropertyFound = false };

        var maxOrder = await _unitOfWork.PropertyImages.Query()
            .Where(pi => pi.PropertyId == propertyId)
            .MaxAsync(pi => (int?)pi.SortOrder) ?? 0;

        var uploaded = new List<PropertyImage>();
        foreach (var image in images)
        {
            if (image.Length > 0)
            {
                var imagePath = await SaveImageAsync(image, "properties");
                var propertyImage = new PropertyImage
                {
                    PropertyId = propertyId,
                    ImagePath = imagePath,
                    SortOrder = ++maxOrder,
                    IsFeatured = false
                };

                await _unitOfWork.PropertyImages.AddAsync(propertyImage);
                await _unitOfWork.SaveChangesAsync();

                uploaded.Add(propertyImage);
            }
        }

        return new GalleryUploadResult { PropertyFound = true, UploadedImages = uploaded };
    }

    public async Task<bool> DeleteGalleryImageAsync(int imageId, int? agentId, string? deletedBy)
    {
        var image = await _unitOfWork.PropertyImages.Query()
            .Include(i => i.Property)
            .FirstOrDefaultAsync(i => i.Id == imageId && i.Property.AgentId == agentId);

        if (image == null) return false;

        image.IsDeleted = true;
        image.DeletedAt = DateTime.UtcNow;
        image.DeletedBy = deletedBy;
        await _unitOfWork.PropertyImages.UpdateAsync(image);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<bool?> ToggleImageFeaturedAsync(int imageId, int? agentId)
    {
        var image = await _unitOfWork.PropertyImages.Query()
            .Include(i => i.Property)
            .FirstOrDefaultAsync(i => i.Id == imageId && i.Property.AgentId == agentId);

        if (image == null) return null;

        image.IsFeatured = !image.IsFeatured;
        await _unitOfWork.PropertyImages.UpdateAsync(image);
        await _unitOfWork.SaveChangesAsync();

        return image.IsFeatured;
    }

    private async Task<string> GenerateUniqueAgentSlugAsync(string name)
    {
        var baseSlug = name.ToLower()
            .Replace(" ", "-")
            .Replace("'", "")
            .Replace("\"", "");
        baseSlug = Regex.Replace(baseSlug, @"[^a-z0-9\-]", "");

        var slug = baseSlug;
        var counter = 1;
        while (await _unitOfWork.Agents.QueryIgnoreFilters().AnyAsync(a => a.Slug == slug))
        {
            slug = $"{baseSlug}-{counter}";
            counter++;
        }
        return slug;
    }

    private async Task<string> GenerateUniqueSlugAsync(string title, int? excludePropertyId = null)
    {
        var baseSlug = title.ToLower()
            .Replace(" ", "-")
            .Replace("'", "")
            .Replace("\"", "");
        baseSlug = Regex.Replace(baseSlug, @"[^a-z0-9\-]", "");

        var slug = baseSlug;
        var counter = 1;
        while (await _unitOfWork.Properties.QueryIgnoreFilters().AnyAsync(p => p.Slug == slug && p.Id != excludePropertyId))
        {
            slug = $"{baseSlug}-{counter}";
            counter++;
        }

        return slug;
    }

    private async Task<string> SaveImageAsync(IFormFile file, string folder)
    {
        var result = await _imageService.UploadAndConvertToWebPAsync(file, folder, new ImageOptions { MaxWidth = 1920, Quality = 85, GenerateThumbnail = folder == "properties", ThumbnailWidth = ImageService.CardThumbnailWidth, ThumbnailHeight = ImageService.CardThumbnailHeight });
        return result.Success ? result.ImagePath! : string.Empty;
    }
}
