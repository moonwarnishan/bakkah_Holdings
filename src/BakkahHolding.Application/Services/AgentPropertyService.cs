using BakkahHolding.Application.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class AgentPropertyService : IAgentPropertyService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IImageService _imageService;
    private readonly ILogger<AgentPropertyService> _logger;

    private readonly IPropertyStatusGuard? _statusGuard;

    public AgentPropertyService(IUnitOfWork unitOfWork, IImageService imageService, ILogger<AgentPropertyService> logger, IPropertyStatusGuard? statusGuard = null)
    {
        _unitOfWork = unitOfWork;
        _imageService = imageService;
        _logger = logger;
        _statusGuard = statusGuard;
    }

    public async Task<(Agent? Agent, bool WasCreated)> GetOrCreateAgentProfileAsync(string? firstName, string? lastName, string? email, string? phone)
    {
        var agent = await _unitOfWork.Agents.Query().IgnoreQueryFilters().FirstOrDefaultAsync(a => a.Email == email && !a.IsDeleted);

        if (agent != null)
        {
            return (agent, false);
        }

        _logger.LogInformation("Creating agent profile for email {Email}", email);
        try
        {
            agent = new Agent
            {
                Name = $"{firstName} {lastName}".Trim(),
                Email = email ?? "",
                Phone = phone ?? "",
                Slug = await GenerateUniqueAgentSlugAsync($"{firstName} {lastName}"),
                IsActive = true
            };
            await _unitOfWork.Agents.AddAsync(agent);
            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Agent profile created with ID {AgentId} for email {Email}", agent.Id, email);

            return (agent, true);
        }
        catch (DbUpdateException)
        {
            // Concurrent creation — re-fetch the profile that was just created by another request
            _unitOfWork.ClearTracking();
            agent = await _unitOfWork.Agents.Query().IgnoreQueryFilters().FirstOrDefaultAsync(a => a.Email == email && !a.IsDeleted);
            _logger.LogWarning("Concurrent agent profile creation detected for email {Email}; re-fetched profile {AgentId}", email, agent?.Id);

            return (agent, false);
        }
    }

    private async Task EnsureNotStatusDrivenAsync(int propertyId)
    {
        if (_statusGuard != null && await _statusGuard.IsStatusDrivenAsync(propertyId))
            throw new PropertyLockedException(propertyId);
    }

    public async Task<(int Limit, int Count, bool CanAdd)> GetPropertyLimitInfoAsync(int agentId)
    {
        var limit = await GetAgentPropertyLimitAsync();
        var count = await _unitOfWork.Properties.CountAsync(p => p.AgentId == agentId && !p.IsDeleted);
        // 0 means unlimited
        var canAdd = limit == 0 || count < limit;
        return (limit, count, canAdd);
    }

    public async Task<(List<Property> Properties, int TotalItems, int TotalPages)> GetAgentPropertiesAsync(int agentId, string? search, int? typeId, int page, int pageSize)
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
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var properties = await query
            .OrderByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (properties, totalItems, totalPages);
    }

    public async Task<Property?> GetPropertyForEditAsync(int id, int agentId)
    {
        return await _unitOfWork.Properties.Query()
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Id == id && p.AgentId == agentId);
    }

    public async Task<Property> CreatePropertyAsync(Property property, int agentId, string? createdByUserId, IFormFile? featuredImage, List<IFormFile>? galleryImages)
    {
        property.AgentId = agentId;
        property.Slug = await GenerateUniqueSlugAsync(property.Title);
        property.CreatedByUserId = createdByUserId;
        property.Status = BakkahHolding.Domain.Entities.PropertyStatus.Available; // status is driven by bookings and leases, never by the form

        // Agents may mark a listing featured/active (their form has those switches), but premium,
        // prime-location and verification are admin decisions: ignore them if posted anyway.
        property.IsPremiumListing = false;
        property.IsPrimeLocation = false;
        property.IsVerified = false;
        property.AdminFeedback = null;
        property.VideoUrl = SafeUrl.HttpOrNull(property.VideoUrl);
        property.VirtualTourUrl = SafeUrl.HttpOrNull(property.VirtualTourUrl);

        if (featuredImage != null)
        {
            property.FeaturedImage = await SaveImage(featuredImage, "properties");
        }

        // Pre-upload gallery images before opening the transaction
        var galleryImagePaths = new List<string>();
        if (galleryImages != null)
        {
            foreach (var image in galleryImages)
            {
                if (image.Length > 0)
                    galleryImagePaths.Add(await SaveImage(image, "properties"));
            }
        }

        // Executed through the EF execution strategy: required now that the DbContext retries
        // transient failures (a bare BeginTransaction would throw InvalidOperationException).
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            await _unitOfWork.Properties.AddAsync(property);
            await _unitOfWork.SaveChangesAsync();

            int sortOrder = 0;
            foreach (var imagePath in galleryImagePaths)
            {
                if (!string.IsNullOrEmpty(imagePath))
                {
                    await _unitOfWork.PropertyImages.AddAsync(new PropertyImage
                    {
                        PropertyId = property.Id,
                        ImagePath = imagePath,
                        SortOrder = ++sortOrder,
                        IsFeatured = false
                    });
                }
            }
            if (galleryImagePaths.Count > 0)
                await _unitOfWork.SaveChangesAsync();
        });

        _logger.LogInformation("Agent created property: {PropertyId} - {Title}", property.Id, property.Title);

        return property;
    }

    public async Task<bool> PropertyExistsForAgentAsync(int id, int agentId)
    {
        return await _unitOfWork.Properties.AnyAsync(p => p.Id == id && p.AgentId == agentId);
    }

    public async Task<bool> UpdatePropertyAsync(int id, int agentId, Property updated, IFormFile? featuredImage)
    {
        var existingProperty = await _unitOfWork.Properties.FirstOrDefaultAsync(p => p.Id == id && p.AgentId == agentId);

        if (existingProperty == null)
        {
            return false;
        }

        existingProperty.Title = updated.Title;
        existingProperty.Slug = await GenerateUniqueSlugAsync(updated.Title, existingProperty.Id);
        existingProperty.Description = updated.Description;
        existingProperty.TitleBn = updated.TitleBn;
        existingProperty.DescriptionBn = updated.DescriptionBn;
        existingProperty.Price = updated.Price;
        existingProperty.PriceLabel = updated.PriceLabel;
        existingProperty.IsNegotiable = updated.IsNegotiable;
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
        existingProperty.IsFeatured = updated.IsFeatured;
        // Status is driven by bookings and leases; it and the active flag are frozen while one is active.
        if (!(_statusGuard != null && await _statusGuard.IsStatusDrivenAsync(existingProperty.Id)))
            existingProperty.IsActive = updated.IsActive;
        existingProperty.PropertyTypeId = updated.PropertyTypeId;
        existingProperty.PropertyCategoryId = updated.PropertyCategoryId;

        if (featuredImage != null)
        {
            var newImage = await SaveImage(featuredImage, "properties");
            if (!string.IsNullOrEmpty(newImage))
                existingProperty.FeaturedImage = newImage;
        }

        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<Property?> DeletePropertyAsync(int id, int agentId, string? deletedBy)
    {
        var property = await _unitOfWork.Properties.FirstOrDefaultAsync(p => p.Id == id && p.AgentId == agentId);

        if (property == null)
        {
            return null;
        }

        await EnsureNotStatusDrivenAsync(property.Id);

        property.IsDeleted = true;
        property.DeletedAt = DateTime.UtcNow;
        property.DeletedBy = deletedBy;
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation("Agent deleted property: {PropertyId} - {Title}", id, property.Title);

        return property;
    }

    public async Task ToggleActiveAsync(int id, int agentId)
    {
        var property = await _unitOfWork.Properties.FirstOrDefaultAsync(p => p.Id == id && p.AgentId == agentId);

        if (property != null)
        {
            if (property.IsActive) await EnsureNotStatusDrivenAsync(property.Id);
            property.IsActive = !property.IsActive;
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task<AgentGalleryUploadResult> UploadGalleryImagesAsync(int propertyId, int? agentId, List<IFormFile> images)
    {
        var property = await _unitOfWork.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.AgentId == agentId);

        if (property == null)
        {
            return new AgentGalleryUploadResult { Success = false, Message = "Property not found." };
        }

        var uploadedImages = new List<UploadedImageInfo>();
        var maxOrder = await _unitOfWork.PropertyImages.Query()
            .Where(pi => pi.PropertyId == propertyId)
            .MaxAsync(pi => (int?)pi.SortOrder) ?? 0;

        foreach (var image in images)
        {
            if (image.Length > 0)
            {
                var imagePath = await SaveImage(image, "properties");
                var propertyImage = new PropertyImage
                {
                    PropertyId = propertyId,
                    ImagePath = imagePath,
                    SortOrder = ++maxOrder,
                    IsFeatured = false
                };

                await _unitOfWork.PropertyImages.AddAsync(propertyImage);
                await _unitOfWork.SaveChangesAsync();

                uploadedImages.Add(new UploadedImageInfo { Id = propertyImage.Id, Path = propertyImage.ImagePath });
            }
        }

        return new AgentGalleryUploadResult
        {
            Success = true,
            Images = uploadedImages,
            Message = $"{uploadedImages.Count} image(s) uploaded."
        };
    }

    public async Task<bool> DeleteGalleryImageAsync(int imageId, int? agentId, string? deletedBy)
    {
        var image = await _unitOfWork.PropertyImages.Query()
            .Include(i => i.Property)
            .FirstOrDefaultAsync(i => i.Id == imageId && i.Property.AgentId == agentId);

        if (image == null)
        {
            return false;
        }

        image.IsDeleted = true;
        image.DeletedAt = DateTime.UtcNow;
        image.DeletedBy = deletedBy;
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<(bool Success, bool IsFeatured)> ToggleImageFeaturedAsync(int imageId, int? agentId)
    {
        var image = await _unitOfWork.PropertyImages.Query()
            .Include(i => i.Property)
            .FirstOrDefaultAsync(i => i.Id == imageId && i.Property.AgentId == agentId);

        if (image == null)
        {
            return (false, false);
        }

        image.IsFeatured = !image.IsFeatured;
        await _unitOfWork.SaveChangesAsync();

        return (true, image.IsFeatured);
    }

    private async Task<int> GetAgentPropertyLimitAsync()
    {
        var setting = await _unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == "agent_property_limit");
        if (setting != null && int.TryParse(setting.Value, out var limit))
        {
            return limit;
        }
        return 10; // Default limit for agents
    }

    private async Task<string> GenerateUniqueAgentSlugAsync(string name)
    {
        var baseSlug = name.ToLower()
            .Replace(" ", "-")
            .Replace("'", "")
            .Replace("\"", "");
        baseSlug = System.Text.RegularExpressions.Regex.Replace(baseSlug, @"[^a-z0-9\-]", "");

        var slug = baseSlug;
        var counter = 1;
        while (await _unitOfWork.Agents.Query().IgnoreQueryFilters().AnyAsync(a => a.Slug == slug))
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
        baseSlug = System.Text.RegularExpressions.Regex.Replace(baseSlug, @"[^a-z0-9\-]", "");

        var slug = baseSlug;
        var counter = 1;
        while (await _unitOfWork.Properties.Query().IgnoreQueryFilters().AnyAsync(p => p.Slug == slug && p.Id != excludePropertyId))
        {
            slug = $"{baseSlug}-{counter}";
            counter++;
        }

        return slug;
    }

    private async Task<string> SaveImage(IFormFile file, string folder)
    {
        var result = await _imageService.UploadAndConvertToWebPAsync(file, folder, new ImageOptions { MaxWidth = 1920, Quality = 85, GenerateThumbnail = folder == "properties", ThumbnailWidth = ImageService.CardThumbnailWidth, ThumbnailHeight = ImageService.CardThumbnailHeight });
        return result.Success ? result.ImagePath! : string.Empty;
    }
}
