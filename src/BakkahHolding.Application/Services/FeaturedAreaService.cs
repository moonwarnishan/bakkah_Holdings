using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class FeaturedAreaService : IFeaturedAreaService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;
    private readonly IImageService _imageService;

    public FeaturedAreaService(IUnitOfWork unitOfWork, ISlugService slugService, IImageService imageService)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
        _imageService = imageService;
    }

    public async Task<IEnumerable<FeaturedArea>> GetAllOrderedAsync()
    {
        return await _unitOfWork.FeaturedAreas.Query()
            .OrderBy(a => a.DisplayOrder)
            .ToListAsync();
    }

    public async Task<FeaturedArea?> GetByIdAsync(int id)
    {
        return await _unitOfWork.FeaturedAreas.GetByIdAsync(id);
    }

    public async Task CreateAsync(FeaturedArea model, IFormFile? image)
    {
        model.Slug = await _slugService.GenerateUniqueAsync(model.Name,
            candidate => _unitOfWork.FeaturedAreas.Query().IgnoreQueryFilters().AnyAsync(a => a.Slug == candidate),
            fallback: "area");

        if (image != null && image.Length > 0)
        {
            var result = await _imageService.UploadAndConvertToWebPAsync(image, "areas", new ImageOptions { MaxWidth = 800, Quality = 85 });
            if (result.Success)
            {
                model.Image = result.ImagePath;
            }
        }

        await _unitOfWork.FeaturedAreas.AddAsync(model);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<bool> UpdateAsync(int id, FeaturedArea model, IFormFile? image)
    {
        var existing = await _unitOfWork.FeaturedAreas.GetByIdAsync(id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = model.Name;
        existing.Slug = await _slugService.GenerateUniqueAsync(model.Name,
            candidate => _unitOfWork.FeaturedAreas.Query().IgnoreQueryFilters().AnyAsync(a => a.Slug == candidate && a.Id != id),
            fallback: "area");
        existing.Description = model.Description;
        existing.NameBn = model.NameBn;
        existing.DescriptionBn = model.DescriptionBn;
        existing.DisplayOrder = model.DisplayOrder;
        existing.IsActive = model.IsActive;
        existing.PropertyCount = model.PropertyCount;

        if (image != null && image.Length > 0)
        {
            var result = await _imageService.UploadAndConvertToWebPAsync(image, "areas", new ImageOptions { MaxWidth = 800, Quality = 85 });
            if (result.Success)
            {
                existing.Image = result.ImagePath;
            }
        }

        await _unitOfWork.FeaturedAreas.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id, string? deletedBy)
    {
        var area = await _unitOfWork.FeaturedAreas.GetByIdAsync(id);
        if (area == null)
        {
            return false;
        }

        area.IsDeleted = true;
        area.DeletedAt = DateTime.UtcNow;
        area.DeletedBy = deletedBy;
        await _unitOfWork.FeaturedAreas.UpdateAsync(area);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }
}
