using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class BlogTagService : IBlogTagService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;

    public BlogTagService(IUnitOfWork unitOfWork, ISlugService slugService)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
    }

    public async Task<(IEnumerable<BlogTag> Tags, int TotalCount)> GetTagsForAdminAsync(string? search, int page, int pageSize)
    {
        var query = _unitOfWork.BlogTags.Query().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(t => t.Name.Contains(search));
        }

        var totalCount = await query.CountAsync();

        var tags = await query
            .OrderBy(t => t.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (tags, totalCount);
    }

    public async Task<BlogTag?> GetTagByIdAsync(int id)
    {
        return await _unitOfWork.BlogTags.GetByIdAsync(id);
    }

    public async Task<BlogTag> CreateTagAsync(BlogTag tag)
    {
        tag.Slug = await _slugService.GenerateUniqueAsync(tag.Name,
            candidate => _unitOfWork.BlogTags.Query().IgnoreQueryFilters().AnyAsync(t => t.Slug == candidate),
            fallback: "tag");

        await _unitOfWork.BlogTags.AddAsync(tag);
        await _unitOfWork.SaveChangesAsync();

        return tag;
    }

    public async Task<bool> UpdateTagAsync(int id, BlogTag tag)
    {
        var existing = await _unitOfWork.BlogTags.GetByIdAsync(id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = tag.Name;
        existing.NameBn = tag.NameBn;
        existing.Slug = await _slugService.GenerateUniqueAsync(tag.Name,
            candidate => _unitOfWork.BlogTags.Query().IgnoreQueryFilters().AnyAsync(t => t.Slug == candidate && t.Id != id),
            fallback: "tag");
        existing.Description = tag.Description;
        existing.IsActive = tag.IsActive;

        await _unitOfWork.BlogTags.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeleteTagAsync(int id, string? deletedBy)
    {
        var tag = await _unitOfWork.BlogTags.GetByIdAsync(id);
        if (tag == null)
        {
            return false;
        }

        tag.IsDeleted = true;
        tag.DeletedAt = DateTime.UtcNow;
        tag.DeletedBy = deletedBy;

        await _unitOfWork.BlogTags.UpdateAsync(tag);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }
}
