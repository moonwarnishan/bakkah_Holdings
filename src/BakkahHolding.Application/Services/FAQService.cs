using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class FAQService : IFAQService
{
    private readonly IUnitOfWork _unitOfWork;

    public FAQService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<IEnumerable<FAQ>> GetAllFAQsAsync()
    {
        return await _unitOfWork.FAQs.GetAllAsync();
    }

    public async Task<IEnumerable<FAQ>> GetActiveFAQsAsync()
    {
        var faqs = await _unitOfWork.FAQs.Query().AsNoTracking()
            .Where(f => f.IsActive)
            .Include(f => f.Category)
            .OrderBy(f => f.Order)
            .ToListAsync();
        return faqs;
    }

    public async Task<IEnumerable<FAQ>> GetFAQsByCategoryAsync(int categoryId)
    {
        var faqs = await _unitOfWork.FAQs.Query().AsNoTracking()
            .Where(f => f.IsActive && f.CategoryId == categoryId)
            .Include(f => f.Category)
            .OrderBy(f => f.Order)
            .ToListAsync();
        return faqs;
    }

    public async Task<IEnumerable<FAQCategory>> GetActiveCategoriesAsync()
    {
        var categories = await _unitOfWork.FAQCategories.Query().AsNoTracking()
            .Where(c => c.IsActive)
            .Include(c => c.FAQs)
            .OrderBy(c => c.Order)
            .ToListAsync();
        return categories;
    }

    public async Task<FAQ?> GetFAQByIdAsync(int id)
    {
        return await _unitOfWork.FAQs.Query()
            .Include(f => f.Category)
            .FirstOrDefaultAsync(f => f.Id == id);
    }

    // Admin: FAQ CRUD

    public async Task<(IEnumerable<FAQ> FAQs, int TotalItems)> GetFAQsPagedAsync(int? categoryId, int page, int pageSize)
    {
        var query = _unitOfWork.FAQs.Query()
            .Include(f => f.Category)
            .AsQueryable();

        if (categoryId.HasValue)
        {
            query = query.Where(f => f.CategoryId == categoryId);
        }

        var totalItems = await query.CountAsync();

        var faqs = await query
            .OrderBy(f => f.Order)
            .ThenByDescending(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (faqs, totalItems);
    }

    public async Task<IEnumerable<FAQCategory>> GetAllCategoriesOrderedAsync()
    {
        return await _unitOfWork.FAQCategories.Query()
            .OrderBy(c => c.Order)
            .ToListAsync();
    }

    public async Task<IEnumerable<FAQCategory>> GetCategoriesForSelectAsync()
    {
        return await _unitOfWork.FAQCategories.Query()
            .OrderBy(c => c.Name)
            .ToListAsync();
    }

    public async Task<FAQ> CreateFAQAsync(FAQ faq)
    {
        await _unitOfWork.FAQs.AddAsync(faq);
        await _unitOfWork.SaveChangesAsync();
        return faq;
    }

    public async Task<bool> UpdateFAQAsync(FAQ faq)
    {
        var existing = await _unitOfWork.FAQs.GetByIdAsync(faq.Id);
        if (existing == null)
        {
            return false;
        }

        existing.Question = faq.Question;
        existing.Answer = faq.Answer;
        existing.QuestionBn = faq.QuestionBn;
        existing.AnswerBn = faq.AnswerBn;
        existing.CategoryId = faq.CategoryId;
        existing.Order = faq.Order;
        existing.IsActive = faq.IsActive;

        await _unitOfWork.FAQs.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteFAQAsync(int id, string? deletedBy)
    {
        var faq = await _unitOfWork.FAQs.GetByIdAsync(id);
        if (faq == null)
        {
            return false;
        }

        faq.IsDeleted = true;
        faq.DeletedAt = DateTime.UtcNow;
        faq.DeletedBy = deletedBy;
        await _unitOfWork.FAQs.UpdateAsync(faq);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    // Admin: FAQCategory CRUD

    public async Task<(IEnumerable<FAQCategory> Categories, int TotalItems)> GetCategoriesPagedAsync(int page, int pageSize)
    {
        var query = _unitOfWork.FAQCategories.Query().AsQueryable();

        var totalItems = await query.CountAsync();

        var categories = await query
            .OrderBy(c => c.Order)
            .ThenByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (categories, totalItems);
    }

    public async Task<FAQCategory?> GetCategoryByIdAsync(int id)
    {
        return await _unitOfWork.FAQCategories.GetByIdAsync(id);
    }

    public async Task<FAQCategory> CreateCategoryAsync(FAQCategory category)
    {
        await _unitOfWork.FAQCategories.AddAsync(category);
        await _unitOfWork.SaveChangesAsync();
        return category;
    }

    public async Task<bool> UpdateCategoryAsync(FAQCategory category)
    {
        var existing = await _unitOfWork.FAQCategories.GetByIdAsync(category.Id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = category.Name;
        existing.Description = category.Description;
        existing.NameBn = category.NameBn;
        existing.Order = category.Order;
        existing.IsActive = category.IsActive;

        await _unitOfWork.FAQCategories.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteCategoryAsync(int id, string? deletedBy)
    {
        var category = await _unitOfWork.FAQCategories.GetByIdAsync(id);
        if (category == null)
        {
            return false;
        }

        category.IsDeleted = true;
        category.DeletedAt = DateTime.UtcNow;
        category.DeletedBy = deletedBy;
        await _unitOfWork.FAQCategories.UpdateAsync(category);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }
}
