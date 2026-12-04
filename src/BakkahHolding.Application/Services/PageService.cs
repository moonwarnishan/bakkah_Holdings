using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class PageService : IPageService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;

    public PageService(IUnitOfWork unitOfWork, ISlugService slugService)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
    }

    public async Task<Page?> GetPageBySlugAsync(string slug)
    {
        return await _unitOfWork.Pages.FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive);
    }

    public async Task<IEnumerable<Page>> GetAllPagesAsync()
    {
        return await _unitOfWork.Pages.Query().AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Title)
            .ToListAsync();
    }

    public async Task<IEnumerable<Page>> GetAllPagesForAdminAsync()
    {
        return await _unitOfWork.Pages.Query()
            .OrderBy(p => p.Title)
            .ToListAsync();
    }

    public async Task<Page?> GetPageByIdAsync(int id)
    {
        return await _unitOfWork.Pages.GetByIdAsync(id);
    }

    public async Task<Page> CreatePageAsync(Page page)
    {
        page.Slug = await _slugService.GenerateUniqueAsync(page.Title,
            candidate => _unitOfWork.Pages.Query().IgnoreQueryFilters().AnyAsync(p => p.Slug == candidate),
            fallback: "page");

        await _unitOfWork.Pages.AddAsync(page);
        await _unitOfWork.SaveChangesAsync();

        return page;
    }

    public async Task<bool> UpdatePageAsync(int id, Page page)
    {
        var existingPage = await _unitOfWork.Pages.GetByIdAsync(id);
        if (existingPage == null)
        {
            return false;
        }

        // The slug is the page's public address (menus, footer links and search engines point at it), so it is
        // generated once on create and never changes when the title is edited.
        existingPage.Title = page.Title;
        existingPage.TitleBn = page.TitleBn;
        existingPage.Content = page.Content;
        existingPage.ContentBn = page.ContentBn;
        existingPage.Description = page.Description;
        existingPage.DescriptionBn = page.DescriptionBn;
        existingPage.MetaTitle = page.MetaTitle;
        existingPage.MetaTitleBn = page.MetaTitleBn;
        existingPage.MetaDescription = page.MetaDescription;
        existingPage.MetaDescriptionBn = page.MetaDescriptionBn;
        existingPage.Template = page.Template;
        existingPage.IsActive = page.IsActive;
        existingPage.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.Pages.UpdateAsync(existingPage);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeletePageAsync(int id, string? deletedBy)
    {
        var page = await _unitOfWork.Pages.GetByIdAsync(id);
        if (page == null)
        {
            return false;
        }

        // Soft delete instead of hard delete
        page.IsDeleted = true;
        page.DeletedAt = DateTime.UtcNow;
        page.DeletedBy = deletedBy;

        await _unitOfWork.Pages.UpdateAsync(page);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }
}
