using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class BlogCategoryService : IBlogCategoryService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;

    public BlogCategoryService(IUnitOfWork unitOfWork, ISlugService slugService)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
    }

    public async Task<IEnumerable<BlogCategory>> GetAllCategoriesAsync()
    {
        return await _unitOfWork.BlogCategories.GetAllAsync();
    }

    public async Task<(IEnumerable<BlogCategory> Categories, int TotalCount)> GetCategoriesPagedAsync(int page, int pageSize)
    {
        var query = _unitOfWork.BlogCategories.Query();

        var totalCount = await query.CountAsync();

        var categories = await query
            .OrderByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (categories, totalCount);
    }

    public async Task<BlogCategory?> GetCategoryByIdAsync(int id)
    {
        return await _unitOfWork.BlogCategories.GetByIdAsync(id);
    }

    public async Task<BlogCategory> CreateCategoryAsync(BlogCategory category)
    {
        category.Slug = await _slugService.GenerateUniqueAsync(category.Name,
            candidate => _unitOfWork.BlogCategories.Query().IgnoreQueryFilters().AnyAsync(c => c.Slug == candidate),
            fallback: "category");

        await _unitOfWork.BlogCategories.AddAsync(category);
        await _unitOfWork.SaveChangesAsync();

        return category;
    }

    public async Task<bool> UpdateCategoryAsync(int id, BlogCategory category)
    {
        var existing = await _unitOfWork.BlogCategories.GetByIdAsync(id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = category.Name;
        existing.NameBn = category.NameBn;
        existing.Slug = await _slugService.GenerateUniqueAsync(category.Name,
            candidate => _unitOfWork.BlogCategories.Query().IgnoreQueryFilters().AnyAsync(c => c.Slug == candidate && c.Id != id),
            fallback: "category");
        existing.IsActive = category.IsActive;

        await _unitOfWork.BlogCategories.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeleteCategoryAsync(int id, string? deletedBy)
    {
        var category = await _unitOfWork.BlogCategories.GetByIdAsync(id);
        if (category == null)
        {
            return false;
        }

        category.IsDeleted = true;
        category.DeletedAt = DateTime.UtcNow;
        category.DeletedBy = deletedBy;

        await _unitOfWork.BlogCategories.UpdateAsync(category);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }
}
