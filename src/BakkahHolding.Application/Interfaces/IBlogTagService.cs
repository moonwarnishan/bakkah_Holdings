using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IBlogTagService
{
    Task<(IEnumerable<BlogTag> Tags, int TotalCount)> GetTagsForAdminAsync(string? search, int page, int pageSize);
    Task<BlogTag?> GetTagByIdAsync(int id);
    Task<BlogTag> CreateTagAsync(BlogTag tag);
    Task<bool> UpdateTagAsync(int id, BlogTag tag);
    Task<bool> DeleteTagAsync(int id, string? deletedBy);
}
