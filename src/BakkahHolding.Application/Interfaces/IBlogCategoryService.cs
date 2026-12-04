using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IBlogCategoryService
{
    Task<IEnumerable<BlogCategory>> GetAllCategoriesAsync();
    Task<(IEnumerable<BlogCategory> Categories, int TotalCount)> GetCategoriesPagedAsync(int page, int pageSize);
    Task<BlogCategory?> GetCategoryByIdAsync(int id);
    Task<BlogCategory> CreateCategoryAsync(BlogCategory category);
    Task<bool> UpdateCategoryAsync(int id, BlogCategory category);
    Task<bool> DeleteCategoryAsync(int id, string? deletedBy);
}
