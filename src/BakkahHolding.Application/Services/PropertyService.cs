using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Common;
using BakkahHolding.Application.DTOs;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class PropertyService : IPropertyService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IImageService _imageService;
    private readonly ISlugService _slugService;

    private static readonly ImageOptions PropertyImageOptions = new() { MaxWidth = 1920, Quality = 85, GenerateThumbnail = true, ThumbnailWidth = ImageService.CardThumbnailWidth, ThumbnailHeight = ImageService.CardThumbnailHeight };

    private readonly IPropertyStatusGuard? _statusGuard;

    public PropertyService(IUnitOfWork unitOfWork, IImageService imageService, ISlugService slugService, IPropertyStatusGuard? statusGuard = null)
    {
        _statusGuard = statusGuard;
        _unitOfWork = unitOfWork;
        _imageService = imageService;
        _slugService = slugService;
    }

    public async Task<IEnumerable<Property>> GetAllPropertiesAsync()
    {
        return await _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Include(p => p.Images)
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<Property>> GetFeaturedPropertiesAsync(int count = 6)
    {
        return await _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Where(p => p.IsActive && p.IsFeatured)
            .OrderByDescending(p => p.CreatedAt)
            .Take(count)
            .ToListAsync();
    }

    public async Task<IEnumerable<Property>> GetLatestPropertiesAsync(int count = 6)
    {
        // Pull a larger recent pool so we have enough variety to pick from.
        var recentProperties = await _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.CreatedAt)
            .Take(Math.Max(count * 10, 100))
            .ToListAsync();

        // Favor variety: the newest property of each distinct property type first.
        var diversified = recentProperties
            .GroupBy(p => p.PropertyTypeId)
            .Select(g => g.First())
            .OrderByDescending(p => p.CreatedAt)
            .ToList();

        if (diversified.Count < count)
        {
            var usedIds = diversified.Select(p => p.Id).ToHashSet();
            var filler = recentProperties.Where(p => !usedIds.Contains(p.Id));
            diversified.AddRange(filler.Take(count - diversified.Count));
        }

        return diversified.Take(count);
    }

    public async Task<Property?> GetPropertyByIdAsync(int id)
    {
        return await _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Id == id);
    }

    public async Task<Property?> GetPropertyBySlugAsync(string slug)
    {
        return await _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Slug == slug);
    }

    public async Task<IEnumerable<Property>> SearchPropertiesAsync(
        string? keyword = null,
        int? typeId = null,
        int? categoryId = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        int? bedrooms = null,
        int? bathrooms = null,
        string? city = null)
    {
        var query = _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Where(p => p.IsActive);

        // A clear listing reference ("BHL-00042", "#42") finds that property whatever the other
        // filters say: the home-page hero always sends Buy, which would otherwise hide a rental.
        if (ParseListingReference(keyword) is { Explicit: true })
        {
            typeId = categoryId = bedrooms = bathrooms = null;
            minPrice = maxPrice = null;
            city = null;
        }

        // Robust keyword search - case insensitive, searches multiple fields
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = ApplyKeyword(query, keyword);
        }

        if (typeId.HasValue && typeId > 0)
            query = query.Where(p => p.PropertyTypeId == typeId);

        if (categoryId.HasValue && categoryId > 0)
            query = query.Where(p => p.PropertyCategoryId == categoryId);

        if (minPrice.HasValue && minPrice > 0)
            query = query.Where(p => p.Price >= minPrice);

        if (maxPrice.HasValue && maxPrice > 0)
            query = query.Where(p => p.Price <= maxPrice);

        if (bedrooms.HasValue && bedrooms > 0)
            query = query.Where(p => p.Bedrooms >= bedrooms);

        if (bathrooms.HasValue && bathrooms > 0)
            query = query.Where(p => p.Bathrooms >= bathrooms);

        // City search - case insensitive
        if (!string.IsNullOrWhiteSpace(city))
        {
            var cityTerm = ClampSearchTerm(city);
            query = query.Where(p =>
                (p.City != null && p.City.ToLower().Contains(cityTerm)) ||
                (p.State != null && p.State.ToLower().Contains(cityTerm)) ||
                (p.Address != null && p.Address.ToLower().Contains(cityTerm)));
        }

        var pinId = PinnedListingId(keyword);
        return await OrderFirst(query, pinId, p => p.IsFeatured, descending: true).ThenByDescending(p => p.CreatedAt).ToListAsync();
    }

    public async Task<(IEnumerable<Property> Properties, int TotalCount)> SearchPropertiesWithPaginationAsync(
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
        int pageSize = 12)
    {
        // Guard against negative OFFSET / absurd page sizes regardless of the caller.
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 12;
        if (pageSize > 100) pageSize = 100;

        var query = _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Where(p => p.IsActive);

        // A clear listing reference ("BHL-00042", "#42") finds that property whatever the other
        // filters say: the home-page hero always sends Buy, which would otherwise hide a rental.
        if (ParseListingReference(keyword) is { Explicit: true })
        {
            mainTypeId = typeId = categoryId = bedrooms = bathrooms = null;
            minPrice = maxPrice = null;
            city = null;
        }

        // Robust keyword search - case insensitive, searches multiple fields
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = ApplyKeyword(query, keyword);
        }

        if (typeId.HasValue && typeId > 0)
            query = query.Where(p => p.PropertyTypeId == typeId);
        else if (mainTypeId.HasValue && mainTypeId > 0)
            query = query.Where(p => p.PropertyType != null && p.PropertyType.PropertyMainTypeId == mainTypeId);

        if (categoryId.HasValue && categoryId > 0)
            query = query.Where(p => p.PropertyCategoryId == categoryId);

        if (minPrice.HasValue && minPrice > 0)
            query = query.Where(p => p.Price >= minPrice);

        if (maxPrice.HasValue && maxPrice > 0)
            query = query.Where(p => p.Price <= maxPrice);

        if (bedrooms.HasValue && bedrooms > 0)
            query = query.Where(p => p.Bedrooms >= bedrooms);

        if (bathrooms.HasValue && bathrooms > 0)
            query = query.Where(p => p.Bathrooms >= bathrooms);

        // City search - case insensitive
        if (!string.IsNullOrWhiteSpace(city))
        {
            var cityTerm = ClampSearchTerm(city);
            query = query.Where(p =>
                (p.City != null && p.City.ToLower().Contains(cityTerm)) ||
                (p.State != null && p.State.ToLower().Contains(cityTerm)) ||
                (p.Address != null && p.Address.ToLower().Contains(cityTerm)));
        }

        // Get total count before pagination
        var totalCount = await query.CountAsync();

        // Apply sorting (a property whose ID was searched for always comes first)
        var pinId = PinnedListingId(keyword);
        query = sortBy?.ToLower() switch
        {
            "newest" => OrderFirst(query, pinId, p => p.CreatedAt, descending: true),
            "price_asc" => OrderFirst(query, pinId, p => p.Price, descending: false),
            "price_desc" => OrderFirst(query, pinId, p => p.Price, descending: true),
            _ => OrderFirst(query, pinId, p => p.IsFeatured, descending: true).ThenByDescending(p => p.CreatedAt)
        };

        // Apply pagination
        var properties = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (properties, totalCount);
    }

    public async Task<IEnumerable<Property>> GetSimilarPropertiesAsync(int excludeId, string? city, int? propertyTypeId, int? propertyCategoryId, int count = 3)
    {
        // Filter candidates in DB — only properties that share at least one attribute
        var candidateQuery = _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Where(p => p.IsActive && p.Id != excludeId);

        if (!string.IsNullOrEmpty(city) || propertyTypeId.HasValue || propertyCategoryId.HasValue)
        {
            candidateQuery = candidateQuery.Where(p =>
                (!string.IsNullOrEmpty(city) && p.City != null && p.City.ToLower() == city.ToLower()) ||
                (propertyTypeId.HasValue && p.PropertyTypeId == propertyTypeId) ||
                (propertyCategoryId.HasValue && p.PropertyCategoryId == propertyCategoryId));
        }

        // Best matches first (same city > same type > same category), then newest, so the scored
        // shortlist below always starts from the most relevant candidates (and is stable).
        var cityLower = city?.ToLower();
        var candidates = await candidateQuery
            .OrderByDescending(p =>
                (cityLower != null && p.City != null && p.City.ToLower() == cityLower ? 3 : 0) +
                (propertyTypeId.HasValue && p.PropertyTypeId == propertyTypeId ? 2 : 0) +
                (propertyCategoryId.HasValue && p.PropertyCategoryId == propertyCategoryId ? 1 : 0))
            .ThenByDescending(p => p.CreatedAt)
            .Take(count * 5)
            .ToListAsync();

        var scored = candidates
            .Select(p => new
            {
                Property = p,
                Score = ((!string.IsNullOrEmpty(city) && string.Equals(p.City, city, StringComparison.OrdinalIgnoreCase)) ? 3 : 0)
                      + (propertyTypeId.HasValue && p.PropertyTypeId == propertyTypeId ? 2 : 0)
                      + (propertyCategoryId.HasValue && p.PropertyCategoryId == propertyCategoryId ? 1 : 0)
            })
            .OrderByDescending(x => x.Score)
            .Take(count)
            .Select(x => x.Property)
            .ToList();

        // Pad with latest active properties if not enough scored results
        if (scored.Count < count)
        {
            var scoredIds = scored.Select(p => p.Id).ToHashSet();
            var extras = await _unitOfWork.Properties.Query().AsNoTracking()
                .Include(p => p.PropertyType)
                .Include(p => p.PropertyCategory)
                .Include(p => p.Agent)
                .Where(p => p.IsActive && p.Id != excludeId && !scoredIds.Contains(p.Id))
                .OrderByDescending(p => p.CreatedAt)
                .Take(count - scored.Count)
                .ToListAsync();
            scored.AddRange(extras);
        }

        return scored;
    }

    public async Task<IEnumerable<Property>> GetPropertiesByAgentAsync(int agentId)
    {
        return await _unitOfWork.Properties.Query().AsNoTracking()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Where(p => p.IsActive && p.AgentId == agentId)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task<int> GetPropertyCountAsync()
    {
        return await _unitOfWork.Properties.CountAsync(p => p.IsActive);
    }

    // --- Admin ---

    public async Task<(IEnumerable<Property> Properties, int TotalItems, int TotalPages)> GetAdminPagedAsync(
        string? search, int? typeId, int? categoryId, int page, int pageSize)
    {
        var query = _unitOfWork.Properties.Query()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(p => p.Title.Contains(search) || (p.Address != null && p.Address.Contains(search)));
        }

        if (typeId.HasValue)
        {
            query = query.Where(p => p.PropertyTypeId == typeId);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(p => p.PropertyCategoryId == categoryId);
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

    public async Task<Property> CreateAdminPropertyAsync(Property property, IFormFile? featuredImage, List<IFormFile>? galleryImages, string? createdByUserId)
    {
        property.Slug = await _slugService.GenerateUniqueAsync(property.Title,
            candidate => _unitOfWork.Properties.Query().IgnoreQueryFilters().AnyAsync(p => p.Slug == candidate),
            fallback: "property");
        property.CreatedByUserId = createdByUserId;

        if (featuredImage != null)
        {
            var imageResult = await _imageService.UploadAndConvertToWebPAsync(featuredImage, "properties", PropertyImageOptions);
            if (imageResult.Success)
            {
                property.FeaturedImage = imageResult.ImagePath;
            }
        }

        // Mutual exclusivity for Premium/Prime flags
        if (property.IsPremiumListing)
            await ClearOtherPremiumListingsAsync(null);
        if (property.IsPrimeLocation)
            await ClearOtherPrimeLocationsAsync(null);

        await _unitOfWork.Properties.AddAsync(property);
        await _unitOfWork.SaveChangesAsync();

        if (galleryImages != null && galleryImages.Count > 0)
        {
            var maxOrder = 0;
            foreach (var image in galleryImages)
            {
                if (image.Length > 0)
                {
                    var imageResult = await _imageService.UploadAndConvertToWebPAsync(image, "properties", PropertyImageOptions);
                    if (imageResult.Success)
                    {
                        await _unitOfWork.PropertyImages.AddAsync(new PropertyImage
                        {
                            PropertyId = property.Id,
                            ImagePath = imageResult.ImagePath!,
                            SortOrder = ++maxOrder,
                            IsFeatured = false
                        });
                    }
                }
            }
            await _unitOfWork.SaveChangesAsync();
        }

        return property;
    }

    public async Task<Property?> GetPropertyForEditAsync(int id)
    {
        return await _unitOfWork.Properties.Query()
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Id == id);
    }

    public async Task<bool> UpdateAdminPropertyAsync(int id, Property property, IFormFile? featuredImage)
    {
        var existingProperty = await _unitOfWork.Properties.GetByIdAsync(id);
        if (existingProperty == null)
        {
            return false;
        }

        existingProperty.Title = property.Title;
        existingProperty.Slug = await _slugService.GenerateUniqueAsync(property.Title,
            candidate => _unitOfWork.Properties.Query().IgnoreQueryFilters().AnyAsync(p => p.Slug == candidate && p.Id != id),
            fallback: "property");
        existingProperty.Description = property.Description;
        existingProperty.TitleBn = property.TitleBn;
        existingProperty.DescriptionBn = property.DescriptionBn;
        existingProperty.RentAmount = property.RentAmount;
        existingProperty.RentPeriod = property.RentPeriod;
        existingProperty.Price = property.Price;
        existingProperty.PriceLabel = property.PriceLabel;
        existingProperty.IsNegotiable = property.IsNegotiable;

        // Mutual exclusivity: only one Premium Listing and one Prime Location at a time
        if (property.IsPremiumListing)
            await ClearOtherPremiumListingsAsync(id);
        if (property.IsPrimeLocation)
            await ClearOtherPrimeLocationsAsync(id);
        existingProperty.IsPremiumListing = property.IsPremiumListing;
        existingProperty.IsPrimeLocation = property.IsPrimeLocation;

        existingProperty.Address = property.Address;
        existingProperty.City = property.City;
        existingProperty.State = property.State;
        existingProperty.ZipCode = property.ZipCode;
        existingProperty.Country = property.Country;
        existingProperty.Latitude = property.Latitude;
        existingProperty.Longitude = property.Longitude;
        existingProperty.Bedrooms = property.Bedrooms;
        existingProperty.Bathrooms = property.Bathrooms;
        existingProperty.Garages = property.Garages;
        existingProperty.Area = property.Area;
        existingProperty.AreaUnit = property.AreaUnit;
        existingProperty.YearBuilt = property.YearBuilt;
        existingProperty.Facilities = property.Facilities;
        existingProperty.IsFeatured = property.IsFeatured;
        existingProperty.IsActive = property.IsActive;
        // Status and the hold are owned by bookings and leases while one is active: never overwrite them by hand.
        var statusDriven = _statusGuard != null && await _statusGuard.IsStatusDrivenAsync(id);
        if (!statusDriven && !(existingProperty.Status == PropertyStatus.Reserved && property.Status == PropertyStatus.Available))
            existingProperty.Status = property.Status;
        existingProperty.PropertyTypeId = property.PropertyTypeId;
        existingProperty.PropertyCategoryId = property.PropertyCategoryId;
        existingProperty.AgentId = property.AgentId;

        if (featuredImage != null)
        {
            var imageResult = await _imageService.UploadAndConvertToWebPAsync(featuredImage, "properties", PropertyImageOptions);
            if (imageResult.Success)
            {
                existingProperty.FeaturedImage = imageResult.ImagePath;
            }
        }

        await _unitOfWork.Properties.UpdateAsync(existingProperty);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> SoftDeletePropertyAsync(int id, string? deletedBy)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(id);
        if (property == null)
        {
            return false;
        }

        if (_statusGuard != null && await _statusGuard.HasFinancialRecordsAsync(property.Id))
            throw new PropertyLockedException(property.Id);

        property.IsDeleted = true;
        property.DeletedAt = DateTime.UtcNow;
        property.DeletedBy = deletedBy;
        await _unitOfWork.Properties.UpdateAsync(property);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ToggleFeaturedAsync(int id)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(id);
        if (property == null)
        {
            return false;
        }

        property.IsFeatured = !property.IsFeatured;
        await _unitOfWork.Properties.UpdateAsync(property);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ToggleActiveAsync(int id)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(id);
        if (property == null)
        {
            return false;
        }

        property.IsActive = !property.IsActive;
        await _unitOfWork.Properties.UpdateAsync(property);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<(bool Found, List<PropertyGalleryImageResult> Images)> UploadGalleryImagesAsync(int propertyId, List<IFormFile> images)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(propertyId);
        if (property == null)
        {
            return (false, new List<PropertyGalleryImageResult>());
        }

        var uploadedImages = new List<PropertyGalleryImageResult>();
        var maxOrder = await _unitOfWork.PropertyImages.Query()
            .Where(pi => pi.PropertyId == propertyId)
            .MaxAsync(pi => (int?)pi.SortOrder) ?? 0;

        foreach (var image in images)
        {
            if (image.Length > 0)
            {
                var imageResult = await _imageService.UploadAndConvertToWebPAsync(image, "properties", PropertyImageOptions);
                if (imageResult.Success)
                {
                    var propertyImage = new PropertyImage
                    {
                        PropertyId = propertyId,
                        ImagePath = imageResult.ImagePath!,
                        SortOrder = ++maxOrder,
                        IsFeatured = false
                    };

                    await _unitOfWork.PropertyImages.AddAsync(propertyImage);
                    await _unitOfWork.SaveChangesAsync();

                    uploadedImages.Add(new PropertyGalleryImageResult
                    {
                        Id = propertyImage.Id,
                        Path = propertyImage.ImagePath,
                        IsFeatured = propertyImage.IsFeatured
                    });
                }
            }
        }

        return (true, uploadedImages);
    }

    public async Task<bool> SoftDeleteGalleryImageAsync(int imageId, string? deletedBy)
    {
        var image = await _unitOfWork.PropertyImages.GetByIdAsync(imageId);
        if (image == null)
        {
            return false;
        }

        // Soft delete instead of hard delete (keep file on disk for recovery)
        image.IsDeleted = true;
        image.DeletedAt = DateTime.UtcNow;
        image.DeletedBy = deletedBy;
        await _unitOfWork.PropertyImages.UpdateAsync(image);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<(bool Found, bool IsFeatured)> ToggleImageFeaturedAsync(int imageId)
    {
        var image = await _unitOfWork.PropertyImages.GetByIdAsync(imageId);
        if (image == null)
        {
            return (false, false);
        }

        image.IsFeatured = !image.IsFeatured;
        await _unitOfWork.PropertyImages.UpdateAsync(image);
        await _unitOfWork.SaveChangesAsync();
        return (true, image.IsFeatured);
    }

    public async Task ReorderGalleryImagesAsync(int propertyId, List<int> imageIds)
    {
        for (int i = 0; i < imageIds.Count; i++)
        {
            var image = await _unitOfWork.PropertyImages.GetByIdAsync(imageIds[i]);
            if (image != null && image.PropertyId == propertyId)
            {
                image.SortOrder = i;
                await _unitOfWork.PropertyImages.UpdateAsync(image);
            }
        }

        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<PropertyDropdownData> GetDropdownDataAsync(int? countryId, int? stateId)
    {
        var data = new PropertyDropdownData
        {
            PropertyMainTypes = await _unitOfWork.PropertyMainTypes.Query().Where(m => m.IsActive).OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ToListAsync(),
            PropertyTypes = await _unitOfWork.PropertyTypes.Query().Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync(),
            PropertyCategories = await _unitOfWork.PropertyCategories.GetAllAsync(),
            Agents = await _unitOfWork.Agents.GetAllAsync(),
            Countries = await _unitOfWork.Countries.Query().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync()
        };

        data.States = countryId.HasValue
            ? await _unitOfWork.States.Query().Where(s => s.CountryId == countryId && s.IsActive).OrderBy(s => s.Name).ToListAsync()
            : Enumerable.Empty<State>();

        data.Cities = stateId.HasValue
            ? await _unitOfWork.Cities.Query().Where(c => c.StateId == stateId && c.IsActive).OrderBy(c => c.Name).ToListAsync()
            : Enumerable.Empty<City>();

        return data;
    }

    private async Task ClearOtherPremiumListingsAsync(int? excludeId)
    {
        var others = await _unitOfWork.Properties.Query()
            .Where(p => p.IsPremiumListing && (!excludeId.HasValue || p.Id != excludeId.Value))
            .ToListAsync();

        foreach (var p in others)
        {
            p.IsPremiumListing = false;
            await _unitOfWork.Properties.UpdateAsync(p);
        }
    }

    private async Task ClearOtherPrimeLocationsAsync(int? excludeId)
    {
        var others = await _unitOfWork.Properties.Query()
            .Where(p => p.IsPrimeLocation && (!excludeId.HasValue || p.Id != excludeId.Value))
            .ToListAsync();

        foreach (var p in others)
        {
            p.IsPrimeLocation = false;
            await _unitOfWork.Properties.UpdateAsync(p);
        }
    }


    public async Task<PropertyFavoriteToggleResult> ToggleFavoriteAsync(string userId, int propertyId)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(propertyId);
        if (property == null)
        {
            return new PropertyFavoriteToggleResult { Success = false, IsFavorited = false, Message = "Property not found" };
        }

        var favorite = await _unitOfWork.FavoriteProperties
            .FirstOrDefaultAsync(f => f.UserId == userId && f.PropertyId == propertyId);

        bool isFavorited;
        if (favorite != null)
        {
            // FavoriteProperty is a pivot/join record, not a soft-deletable domain
            // entity — the original code hard-removed the row, and re-toggling relies
            // on the row being gone (queries don't filter by IsDeleted), so a real
            // delete is required here to keep favorite/unfavorite behavior identical.
            await _unitOfWork.FavoriteProperties.DeleteAsync(favorite);
            isFavorited = false;
        }
        else
        {
            await _unitOfWork.FavoriteProperties.AddAsync(new FavoriteProperty
            {
                UserId = userId,
                PropertyId = propertyId
            });
            isFavorited = true;
        }

        await _unitOfWork.SaveChangesAsync();

        return new PropertyFavoriteToggleResult
        {
            Success = true,
            IsFavorited = isFavorited,
            Message = isFavorited ? "Added to favorites" : "Removed from favorites"
        };
    }

    public async Task<bool> IsFavoritedAsync(string userId, int propertyId)
    {
        return await _unitOfWork.FavoriteProperties
            .AnyAsync(f => f.UserId == userId && f.PropertyId == propertyId);
    }

    public async Task<IEnumerable<int>> GetFavoritePropertyIdsAsync(string userId)
    {
        return await _unitOfWork.FavoriteProperties.Query()
            .Where(f => f.UserId == userId)
            .Select(f => f.PropertyId)
            .ToListAsync();
    }

    public async Task<PropertyShareInfoDto?> GetShareInfoAsync(int propertyId)
    {
        return await _unitOfWork.Properties.Query()
            .Where(p => p.Id == propertyId && p.IsActive)
            .Select(p => new PropertyShareInfoDto
            {
                Id = p.Id,
                Title = p.Title,
                Slug = p.Slug,
                Address = p.Address,
                City = p.City,
                Price = p.Price,
                FeaturedImage = p.FeaturedImage
            })
            .FirstOrDefaultAsync();
    }

    public async Task<PropertyApiSearchResultDto> SearchPropertiesForApiAsync(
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
        int pageSize = 12)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 12;
        if (pageSize > 100) pageSize = 100;

        var query = _unitOfWork.Properties.Query()
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Agent)
            .Where(p => p.IsActive);

        // A clear listing reference ("BHL-00042", "#42") finds that property whatever the other
        // filters say: the home-page hero always sends Buy, which would otherwise hide a rental.
        if (ParseListingReference(keyword) is { Explicit: true })
        {
            mainTypeId = typeId = categoryId = bedrooms = bathrooms = null;
            minPrice = maxPrice = null;
            city = null;
        }

        // Keyword search - case insensitive
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = ApplyKeyword(query, keyword);
        }

        if (typeId.HasValue && typeId > 0)
            query = query.Where(p => p.PropertyTypeId == typeId);
        else if (mainTypeId.HasValue && mainTypeId > 0)
            query = query.Where(p => p.PropertyType != null && p.PropertyType.PropertyMainTypeId == mainTypeId);

        if (categoryId.HasValue && categoryId > 0)
            query = query.Where(p => p.PropertyCategoryId == categoryId);

        if (minPrice.HasValue && minPrice > 0)
            query = query.Where(p => p.Price >= minPrice);

        if (maxPrice.HasValue && maxPrice > 0)
            query = query.Where(p => p.Price <= maxPrice);

        if (bedrooms.HasValue && bedrooms > 0)
            query = query.Where(p => p.Bedrooms >= bedrooms);

        if (bathrooms.HasValue && bathrooms > 0)
            query = query.Where(p => p.Bathrooms >= bathrooms);

        if (!string.IsNullOrWhiteSpace(city))
        {
            var cityTerm = ClampSearchTerm(city);
            query = query.Where(p =>
                (p.City != null && p.City.ToLower().Contains(cityTerm)) ||
                (p.State != null && p.State.ToLower().Contains(cityTerm)) ||
                (p.Address != null && p.Address.ToLower().Contains(cityTerm)));
        }

        // Get total count before pagination
        var totalCount = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);

        // Adjust page if out of range
        if (page > totalPages && totalPages > 0) page = totalPages;

        // Sorting (a property whose ID was searched for always comes first)
        var pinId = PinnedListingId(keyword);
        query = sortBy switch
        {
            "price_asc" => OrderFirst(query, pinId, p => p.Price, descending: false),
            "price_desc" => OrderFirst(query, pinId, p => p.Price, descending: true),
            "newest" => OrderFirst(query, pinId, p => p.CreatedAt, descending: true),
            "oldest" => OrderFirst(query, pinId, p => p.CreatedAt, descending: false),
            _ => OrderFirst(query, pinId, p => p.IsFeatured, descending: true).ThenByDescending(p => p.CreatedAt)
        };

        // Apply pagination
        var properties = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new PropertyApiSearchItemDto
            {
                Id = p.Id,
                Title = p.Title,
                Slug = p.Slug,
                Address = p.Address,
                City = p.City,
                State = p.State,
                Price = p.Price,
                PriceLabel = p.PriceLabel,
                IsNegotiable = p.IsNegotiable,
                Bedrooms = p.Bedrooms,
                Bathrooms = p.Bathrooms,
                Area = p.Area,
                AreaUnit = p.AreaUnit,
                FeaturedImage = p.FeaturedImage,
                IsFeatured = p.IsFeatured,
                Status = p.Status.ToString(),
                PropertyType = p.PropertyType != null ? p.PropertyType.Name : null,
                PropertyCategory = p.PropertyCategory != null ? p.PropertyCategory.Name : null,
                AgentName = p.Agent != null ? p.Agent.Name : null,
                AgentPhoto = p.Agent != null ? p.Agent.Photo : null
            }).ToListAsync();

        return new PropertyApiSearchResultDto
        {
            Properties = properties,
            TotalCount = totalCount,
            CurrentPage = page,
            PageSize = pageSize,
            TotalPages = totalPages
        };
    }

    // Free-text terms feed LOWER(col) LIKE '%term%' across nine columns. Bound their length so a
    // bot cannot ship multi-kilobyte patterns that make every search a worst-case scan.
    public async Task<List<BakkahHolding.Application.DTOs.PropertyCompareDto>> GetCompareAsync(IEnumerable<int> ids)
    {
        var wanted = ids.Where(i => i > 0).Distinct().Take(4).ToList();
        if (wanted.Count == 0) return new();

        var rows = await _unitOfWork.Properties.Query().AsNoTracking()
            .Where(p => wanted.Contains(p.Id) && p.IsActive)
            .Select(p => new
            {
                p.Id, p.Title, p.Slug, p.FeaturedImage, p.Price, p.PriceLabel, p.IsNegotiable, p.Status,
                Purpose = p.PropertyCategory != null ? p.PropertyCategory.Name : null,
                Type = p.PropertyType != null ? p.PropertyType.Name : null,
                p.City, p.State, p.Address, p.Bedrooms, p.Bathrooms, p.Garages, p.Area, p.AreaUnit, p.YearBuilt,
                p.Facilities, p.IsFeatured, p.IsVerified, p.VideoUrl, p.CreatedAt,
                Photos = p.Images.Count(),
                AgentName = p.Agent != null ? p.Agent.Name : null,
                AgentPhone = p.Agent != null ? p.Agent.Phone : null
            })
            .ToListAsync();

        // keep the order the visitor picked them in
        return rows.OrderBy(r => wanted.IndexOf(r.Id)).Select(r =>
        {
            var p = ComparePricing(r.Price, r.PriceLabel, r.Purpose, r.Area, r.AreaUnit);
            return new BakkahHolding.Application.DTOs.PropertyCompareDto
        {
            Id = r.Id,
            Title = r.Title,
            Url = BakkahHolding.Application.Common.PropertyUrl.For(r.Id, r.Slug),
            Image = r.FeaturedImage,
            Price = r.Price,
            PriceLabel = r.PriceLabel,
            PriceUnit = p.Unit,
            PricePeriod = p.Period,
            TotalPrice = p.Total,
            PricePerSqft = p.PerSqft,
            SizeSqft = p.Sqft,
            IsNegotiable = r.IsNegotiable,
            Status = r.Status.ToString(),
            Purpose = r.Purpose,
            PropertyType = r.Type,
            Area = r.City,
            District = r.State,
            Address = r.Address,
            Bedrooms = r.Bedrooms,
            Bathrooms = r.Bathrooms,
            Parking = r.Garages,
            Size = r.Area,
            SizeUnit = string.IsNullOrWhiteSpace(r.AreaUnit) ? "sqft" : r.AreaUnit,
            PricePerUnit = p.PerSqft,
            YearBuilt = r.YearBuilt is > 0 ? r.YearBuilt : null,
            Amenities = (r.Facilities ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            IsFeatured = r.IsFeatured,
            IsVerified = r.IsVerified,
            HasVideo = !string.IsNullOrWhiteSpace(r.VideoUrl),
            PhotoCount = r.Photos + (string.IsNullOrEmpty(r.FeaturedImage) ? 0 : 1),
            ListedOn = r.CreatedAt,
            AgentName = r.AgentName,
            AgentPhone = r.AgentPhone
        };
        }).ToList();
    }

    // Square feet in one unit of each area unit the listing forms offer (Bangladesh measures).
    private static readonly Dictionary<string, decimal> SqftPerUnit = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sqft"] = 1m, ["sft"] = 1m, ["sq ft"] = 1m, ["sqm"] = 10.7639m, ["katha"] = 720m, ["kattha"] = 720m,
        ["bigha"] = 14400m, ["acres"] = 43560m, ["acre"] = 43560m, ["decimal"] = 435.6m, ["shotok"] = 435.6m
    };

    /// <summary>
    /// What a listing's price actually means. The price label decides: "Per Sqft"/"Per Katha"/"Per Bigha"
    /// make it a unit rate (total = rate x size), "Per Month/Year/Day" make it rent for that period,
    /// otherwise it is the full asking price (rent listings without a period are monthly).
    /// Everything is converted to square feet so listings measured differently still compare.
    /// </summary>
    private static (string? Unit, string? Period, decimal? Total, decimal? PerSqft, decimal? Sqft) ComparePricing(
        decimal price, string? label, string? purpose, decimal? area, string? areaUnit)
    {
        var l = (label ?? string.Empty).Trim().ToLowerInvariant();
        var unitFactor = SqftPerUnit.TryGetValue((areaUnit ?? "sqft").Trim(), out var f) ? f : 1m;
        decimal? sqft = area is > 0 ? Math.Round(area.Value * unitFactor, 0) : null;

        string? period = l.Contains("month") ? "month" : l.Contains("year") ? "year" : l.Contains("day") ? "day"
            : (purpose ?? string.Empty).Contains("rent", StringComparison.OrdinalIgnoreCase) ? "month" : null;

        string? rateUnit = l.Contains("sqft") || l.Contains("sft") || l.Contains("sq ft") ? "sqft"
            : l.Contains("katha") ? "katha" : l.Contains("bigha") ? "bigha" : null;

        if (price <= 0) return (rateUnit, period, null, null, sqft);

        if (rateUnit != null)
        {
            var perSqft = price / SqftPerUnit[rateUnit];
            return (rateUnit, period, sqft is > 0 ? Math.Round(perSqft * sqft.Value, 0) : null, Math.Round(perSqft, 0), sqft);
        }

        return (null, period, price, sqft is > 0 ? Math.Round(price / sqft.Value, 0) : null, sqft);
    }
    // ---- keyword search ------------------------------------------------------------------
    // The old search looked for the whole phrase inside one field, so "gulshan apartment" or
    // "flat in banani" found nothing although "gulshan" alone found dozens. Now every word must
    // appear somewhere (title, area, address, type, description ...), filler words and
    // punctuation are ignored, "flat"/"apartment" are treated alike, and "3 bed" / "2 bath"
    // become real bedroom / bathroom filters.
    private static readonly HashSet<string> SearchStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "in", "at", "the", "a", "an", "for", "near", "of", "with", "and", "to", "on", "or", "by", "&",
        "property", "properties", "dhaka", "bd", "bangladesh"
    };

    private static readonly Dictionary<string, string> SearchSynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["flat"] = "apartment", ["flats"] = "apartment", ["apartments"] = "apartment", ["apartment"] = "flat",
        ["plots"] = "plot", ["lands"] = "land", ["houses"] = "house", ["duplexes"] = "duplex",
        ["sale"] = "sell", ["rent"] = "rental", ["shops"] = "shop", ["offices"] = "office"
    };

    private static readonly System.Text.RegularExpressions.Regex BedPattern =
        new(@"\b(\d{1,2})\s*-?\s*(?:bed|beds|bedroom|bedrooms|br|bhk|room|rooms)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex BathPattern =
        new(@"\b(\d{1,2})\s*-?\s*(?:bath|baths|bathroom|bathrooms|washroom|washrooms|toilet|toilets)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // Property/listing ID typed into the search box. The details page shows the ID as "Reference:
    // BHL-00042" (BHL- + Id padded to 5 digits), so accept that and the common ways people retype it:
    // "BHL-00042", "bhl 42", "BHL42", "#42", "ID 42", "Ref: BHL-42", "property id 42", or just "42".
    private static readonly System.Text.RegularExpressions.Regex ListingReferencePattern =
        new(@"^(?:(?<label>(?:property|listing)?\s*(?:id|ref|reference)\.?)\s*[:#]?\s*)?(?<prefix>bhl\s*-?\s*|#\s*)?0*(?<id>\d{1,9})$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Reads a property ID out of a search keyword. <c>Explicit</c> is true when the user clearly
    /// meant an ID (BHL-/# prefix or an "ID"/"Ref" label); a bare number like "42" is not explicit,
    /// because it can just as well be a road number or postcode.
    /// </summary>
    private static (int Id, bool Explicit)? ParseListingReference(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return null;
        var m = ListingReferencePattern.Match(keyword.Trim());
        if (!m.Success || !int.TryParse(m.Groups["id"].Value, out var id) || id <= 0) return null;
        return (id, m.Groups["label"].Success || m.Groups["prefix"].Success);
    }

    /// <summary>Id to float to the top of the results (0 = none; identity ids start at 1).</summary>
    private static int PinnedListingId(string? keyword) => ParseListingReference(keyword)?.Id ?? 0;

    /// <summary>
    /// First sort key, preceded by "searched-for ID first" only when the keyword was a number. Adding
    /// the pin unconditionally would make SQL Server sort every row instead of reading the
    /// (IsActive, IsFeatured, CreatedAt) index in order.
    /// </summary>
    private static IOrderedQueryable<Property> OrderFirst<TKey>(IQueryable<Property> query, int pinId,
        System.Linq.Expressions.Expression<Func<Property, TKey>> key, bool descending)
    {
        if (pinId > 0)
        {
            var pinned = query.OrderByDescending(p => p.Id == pinId);
            return descending ? pinned.ThenByDescending(key) : pinned.ThenBy(key);
        }
        return descending ? query.OrderByDescending(key) : query.OrderBy(key);
    }

    private static IQueryable<Property> ApplyKeyword(IQueryable<Property> query, string keyword)
    {
        // An explicit listing reference ("BHL-00042", "#42", "ID 42") means exactly that property.
        var reference = ParseListingReference(keyword);
        if (reference is { Explicit: true })
        {
            var refId = reference.Value.Id;
            return query.Where(p => p.Id == refId);
        }
        // A bare number also matches the property with that Id, on top of the normal text match
        // (callers sort that property first via PinnedListingId).
        var bareId = reference?.Id ?? 0;

        var text = ClampSearchTerm(keyword);

        var bed = BedPattern.Match(text);
        if (bed.Success && int.TryParse(bed.Groups[1].Value, out var beds) && beds > 0)
        {
            query = query.Where(p => p.Bedrooms >= beds);
            text = BedPattern.Replace(text, " ");
        }
        var bath = BathPattern.Match(text);
        if (bath.Success && int.TryParse(bath.Groups[1].Value, out var baths) && baths > 0)
        {
            query = query.Where(p => p.Bathrooms >= baths);
            text = BathPattern.Replace(text, " ");
        }

        var words = System.Text.RegularExpressions.Regex.Split(text, @"[\s,;/|()\-]+")
            .Select(w => w.Trim('.', '\'', '"'))
            .Where(w => w.Length > 0 && !SearchStopWords.Contains(w))
            .Distinct()
            .Take(6)
            .ToList();

        foreach (var word in words)
        {
            var a = word;
            var b = SearchSynonyms.TryGetValue(word, out var alt) ? alt : word;
            query = query.Where(p =>
                p.Id == bareId ||
                p.Title.ToLower().Contains(a) || p.Title.ToLower().Contains(b) ||
                (p.Address != null && (p.Address.ToLower().Contains(a) || p.Address.ToLower().Contains(b))) ||
                (p.City != null && (p.City.ToLower().Contains(a) || p.City.ToLower().Contains(b))) ||
                (p.State != null && (p.State.ToLower().Contains(a) || p.State.ToLower().Contains(b))) ||
                (p.ZipCode != null && p.ZipCode.ToLower().Contains(a)) ||
                (p.Description != null && (p.Description.ToLower().Contains(a) || p.Description.ToLower().Contains(b))) ||
                (p.Facilities != null && (p.Facilities.ToLower().Contains(a) || p.Facilities.ToLower().Contains(b))) ||
                (p.PropertyType != null && (p.PropertyType.Name.ToLower().Contains(a) || p.PropertyType.Name.ToLower().Contains(b))) ||
                (p.PropertyCategory != null && (p.PropertyCategory.Name.ToLower().Contains(a) || p.PropertyCategory.Name.ToLower().Contains(b))));
        }

        return query;
    }
    private const int MaxSearchTermLength = 100;

    private static string ClampSearchTerm(string value)
    {
        var term = value.Trim().ToLower();
        return term.Length > MaxSearchTermLength ? term.Substring(0, MaxSearchTermLength) : term;
    }
}
