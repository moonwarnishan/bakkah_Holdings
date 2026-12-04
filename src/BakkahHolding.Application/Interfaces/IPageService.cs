using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IPageService
{
    Task<Page?> GetPageBySlugAsync(string slug);
    Task<IEnumerable<Page>> GetAllPagesAsync();

    // Admin CRUD
    Task<IEnumerable<Page>> GetAllPagesForAdminAsync();
    Task<Page?> GetPageByIdAsync(int id);
    Task<Page> CreatePageAsync(Page page);
    Task<bool> UpdatePageAsync(int id, Page page);
    Task<bool> DeletePageAsync(int id, string? deletedBy);
}
