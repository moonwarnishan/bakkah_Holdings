using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class BlogService : IBlogService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;
    private readonly IImageService _imageService;

    public BlogService(IUnitOfWork unitOfWork, ISlugService slugService, IImageService imageService)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
        _imageService = imageService;
    }

    public async Task<IEnumerable<Blog>> GetAllBlogsAsync()
    {
        return await _unitOfWork.Blogs.Query()
            .Include(b => b.BlogCategory)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<Blog>> GetPublishedBlogsAsync()
    {
        return await ProjectForListAsync(_unitOfWork.Blogs.Query().AsNoTracking()
            .Where(b => b.IsPublished)
            .OrderByDescending(b => b.PublishedAt ?? b.CreatedAt));
    }

    public async Task<(IEnumerable<Blog> Blogs, int TotalCount)> GetPublishedBlogsPagedAsync(int page = 1, int pageSize = 9, string? search = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 9;

        var filtered = _unitOfWork.Blogs.Query().AsNoTracking().Where(b => b.IsPublished);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > 100) term = term[..100];
            filtered = filtered.Where(b => b.Title.Contains(term) || (b.Excerpt != null && b.Excerpt.Contains(term)));
        }
        var query = filtered.OrderByDescending(b => b.PublishedAt ?? b.CreatedAt);

        var totalCount = await query.CountAsync();
        var blogs = await ProjectForListAsync(query.Skip((page - 1) * pageSize).Take(pageSize));
        return (blogs, totalCount);
    }

    public async Task<IEnumerable<Blog>> GetLatestBlogsAsync(int count = 3)
    {
        return await ProjectForListAsync(_unitOfWork.Blogs.Query().AsNoTracking()
            .Where(b => b.IsPublished)
            .OrderByDescending(b => b.PublishedAt ?? b.CreatedAt)
            .Take(count));
    }

    /// <summary>
    /// List pages render title, excerpt, image, author, date and category only. Loading the
    /// Content column too (nvarchar(max), several megabytes for raw-HTML posts) made the blog
    /// index take ~2 s per hit; this projection leaves Content behind in the database.
    /// </summary>
    private static async Task<List<Blog>> ProjectForListAsync(IQueryable<Blog> query)
    {
        var rows = await query
            .Select(b => new
            {
                b.Id, b.Title, b.Slug, b.Excerpt, b.FeaturedImage, b.Author, b.UserId, b.ViewCount,
                b.IsPublished, b.IsFeatured, b.IsRawHtml, b.PublishedAt, b.CreatedAt, b.UpdatedAt,
                b.BlogCategoryId, b.BlogCategory
            })
            .ToListAsync();

        return rows.Select(r => new Blog
        {
            Id = r.Id,
            Title = r.Title,
            Slug = r.Slug,
            Excerpt = r.Excerpt,
            FeaturedImage = r.FeaturedImage,
            Author = r.Author,
            UserId = r.UserId,
            ViewCount = r.ViewCount,
            IsPublished = r.IsPublished,
            IsFeatured = r.IsFeatured,
            IsRawHtml = r.IsRawHtml,
            PublishedAt = r.PublishedAt,
            CreatedAt = r.CreatedAt,
            UpdatedAt = r.UpdatedAt,
            BlogCategoryId = r.BlogCategoryId,
            BlogCategory = r.BlogCategory
        }).ToList();
    }

    public async Task<Blog?> GetBlogByIdAsync(int id)
    {
        return await _unitOfWork.Blogs.Query()
            .Include(b => b.BlogCategory)
            .FirstOrDefaultAsync(b => b.Id == id);
    }

    public async Task<Blog?> GetBlogBySlugAsync(string slug)
    {
        return await _unitOfWork.Blogs.Query().AsNoTracking()
            .Include(b => b.BlogCategory)
            .FirstOrDefaultAsync(b => b.Slug == slug);
    }

    public async Task<IEnumerable<Blog>> GetBlogsByCategoryAsync(int categoryId)
    {
        return await _unitOfWork.Blogs.Query().AsNoTracking()
            .Include(b => b.BlogCategory)
            .Where(b => b.IsPublished && b.BlogCategoryId == categoryId)
            .OrderByDescending(b => b.PublishedAt ?? b.CreatedAt)
            .ToListAsync();
    }

    public async Task<(IEnumerable<Blog> Blogs, int TotalCount)> GetBlogsByCategoryPagedAsync(int categoryId, int page = 1, int pageSize = 9)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 9;

        var query = _unitOfWork.Blogs.Query().AsNoTracking()
            .Where(b => b.IsPublished && b.BlogCategoryId == categoryId)
            .OrderByDescending(b => b.PublishedAt ?? b.CreatedAt);

        var totalCount = await query.CountAsync();
        var blogs = await ProjectForListAsync(query.Skip((page - 1) * pageSize).Take(pageSize));
        return (blogs, totalCount);
    }

    public async Task IncrementViewCountAsync(int id)
    {
        // Atomic server-side increment: no entity tracking, no lost updates when two readers
        // open the same post at once, and nothing else in the unit of work gets saved as a side effect.
        await _unitOfWork.Blogs.Query()
            .Where(b => b.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.ViewCount, b => b.ViewCount + 1));
    }

    public async Task<(IEnumerable<Blog> Blogs, int TotalCount)> GetBlogsForAdminAsync(string? search, int? categoryId, int page, int pageSize)
    {
        var query = _unitOfWork.Blogs.Query()
            .Include(b => b.BlogCategory)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(b => b.Title.Contains(search));
        }

        if (categoryId.HasValue)
        {
            query = query.Where(b => b.BlogCategoryId == categoryId);
        }

        var totalCount = await query.CountAsync();

        var blogs = await query
            .OrderByDescending(b => b.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (blogs, totalCount);
    }

    public async Task<Blog> CreateBlogAsync(Blog blog, IFormFile? featuredImage)
    {
        blog.Slug = await _slugService.GenerateUniqueAsync(blog.Title,
            candidate => _unitOfWork.Blogs.Query().IgnoreQueryFilters().AnyAsync(b => b.Slug == candidate),
            fallback: "post");

        if (featuredImage != null && featuredImage.Length > 0)
        {
            var imageResult = await _imageService.UploadAndConvertToWebPAsync(featuredImage, "blogs", new ImageOptions { MaxWidth = 1200, Quality = 85 });
            if (imageResult.Success)
            {
                blog.FeaturedImage = imageResult.ImagePath;
            }
        }

        if (blog.IsPublished)
        {
            blog.PublishedAt = DateTime.UtcNow;
        }

        await _unitOfWork.Blogs.AddAsync(blog);
        await _unitOfWork.SaveChangesAsync();

        return blog;
    }

    public async Task<bool> UpdateBlogAsync(int id, Blog blog, IFormFile? featuredImage)
    {
        var existingBlog = await _unitOfWork.Blogs.GetByIdAsync(id);
        if (existingBlog == null)
        {
            return false;
        }

        existingBlog.Title = blog.Title;
        existingBlog.Slug = await _slugService.GenerateUniqueAsync(blog.Title,
            candidate => _unitOfWork.Blogs.Query().IgnoreQueryFilters().AnyAsync(b => b.Slug == candidate && b.Id != id),
            fallback: "post");
        existingBlog.Content = blog.Content;
        existingBlog.TitleBn = blog.TitleBn;
        existingBlog.ExcerptBn = blog.ExcerptBn;
        existingBlog.ContentBn = blog.ContentBn;
        existingBlog.IsRawHtml = blog.IsRawHtml;
        existingBlog.Excerpt = blog.Excerpt;
        existingBlog.Author = blog.Author;
        existingBlog.BlogCategoryId = blog.BlogCategoryId;
        existingBlog.IsPublished = blog.IsPublished;

        if (blog.IsPublished && !existingBlog.PublishedAt.HasValue)
        {
            existingBlog.PublishedAt = DateTime.UtcNow;
        }

        if (featuredImage != null)
        {
            var imageResult = await _imageService.UploadAndConvertToWebPAsync(featuredImage, "blogs", new ImageOptions { MaxWidth = 1200, Quality = 85 });
            if (imageResult.Success)
            {
                existingBlog.FeaturedImage = imageResult.ImagePath;
            }
        }

        await _unitOfWork.Blogs.UpdateAsync(existingBlog);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeleteBlogAsync(int id, string? deletedBy)
    {
        var blog = await _unitOfWork.Blogs.GetByIdAsync(id);
        if (blog == null)
        {
            return false;
        }

        // Soft delete instead of hard delete
        blog.IsDeleted = true;
        blog.DeletedAt = DateTime.UtcNow;
        blog.DeletedBy = deletedBy;

        await _unitOfWork.Blogs.UpdateAsync(blog);
        await _unitOfWork.SaveChangesAsync();

        return true;
    }
}
