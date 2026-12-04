using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IBlogService
{
    Task<IEnumerable<Blog>> GetAllBlogsAsync();
    Task<IEnumerable<Blog>> GetPublishedBlogsAsync();
    Task<(IEnumerable<Blog> Blogs, int TotalCount)> GetPublishedBlogsPagedAsync(int page = 1, int pageSize = 9, string? search = null);
    Task<IEnumerable<Blog>> GetLatestBlogsAsync(int count = 3);
    Task<Blog?> GetBlogByIdAsync(int id);
    Task<Blog?> GetBlogBySlugAsync(string slug);
    Task<IEnumerable<Blog>> GetBlogsByCategoryAsync(int categoryId);
    Task<(IEnumerable<Blog> Blogs, int TotalCount)> GetBlogsByCategoryPagedAsync(int categoryId, int page = 1, int pageSize = 9);
    Task IncrementViewCountAsync(int id);

    // Admin CRUD
    Task<(IEnumerable<Blog> Blogs, int TotalCount)> GetBlogsForAdminAsync(string? search, int? categoryId, int page, int pageSize);
    Task<Blog> CreateBlogAsync(Blog blog, IFormFile? featuredImage);
    Task<bool> UpdateBlogAsync(int id, Blog blog, IFormFile? featuredImage);
    Task<bool> DeleteBlogAsync(int id, string? deletedBy);
}
