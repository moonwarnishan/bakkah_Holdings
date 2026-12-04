using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IFAQService
{
    Task<IEnumerable<FAQ>> GetAllFAQsAsync();
    Task<IEnumerable<FAQ>> GetActiveFAQsAsync();
    Task<IEnumerable<FAQ>> GetFAQsByCategoryAsync(int categoryId);
    Task<IEnumerable<FAQCategory>> GetActiveCategoriesAsync();
    Task<FAQ?> GetFAQByIdAsync(int id);

    // Admin: FAQ CRUD
    Task<(IEnumerable<FAQ> FAQs, int TotalItems)> GetFAQsPagedAsync(int? categoryId, int page, int pageSize);
    Task<IEnumerable<FAQCategory>> GetAllCategoriesOrderedAsync();
    Task<IEnumerable<FAQCategory>> GetCategoriesForSelectAsync();
    Task<FAQ> CreateFAQAsync(FAQ faq);
    Task<bool> UpdateFAQAsync(FAQ faq);
    Task<bool> DeleteFAQAsync(int id, string? deletedBy);

    // Admin: FAQCategory CRUD
    Task<(IEnumerable<FAQCategory> Categories, int TotalItems)> GetCategoriesPagedAsync(int page, int pageSize);
    Task<FAQCategory?> GetCategoryByIdAsync(int id);
    Task<FAQCategory> CreateCategoryAsync(FAQCategory category);
    Task<bool> UpdateCategoryAsync(FAQCategory category);
    Task<bool> DeleteCategoryAsync(int id, string? deletedBy);
}
