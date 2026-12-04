using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Blogs.View)]
public class BlogsController : Controller
{
    private readonly IBlogService _blogService;
    private readonly IBlogCategoryService _blogCategoryService;
    private readonly ILogger<BlogsController> _logger;

    public BlogsController(
        IBlogService blogService,
        IBlogCategoryService blogCategoryService,
        ILogger<BlogsController> logger)
    {
        _blogService = blogService;
        _blogCategoryService = blogCategoryService;
        _logger = logger;
    }

    public async Task<IActionResult> Index(string? search, int? categoryId, int page = 1)
    {
        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (blogs, totalItems) = await _blogService.GetBlogsForAdminAsync(search, categoryId, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Categories = await _blogCategoryService.GetAllCategoriesAsync();
        ViewBag.Search = search;
        ViewBag.CategoryId = categoryId;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(blogs);
    }

    [HasPermission(Permissions.Blogs.Create)]
    public async Task<IActionResult> Create()
    {
        ViewBag.Categories = new SelectList(await _blogCategoryService.GetAllCategoriesAsync(), "Id", "Name");
        return View(new Blog());
    }

    [HasPermission(Permissions.Blogs.Create)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Blog blog, IFormFile? featuredImage)
    {
        // Raw HTML runs script, so it needs the dedicated high-trust permission (never implied by Blogs.Create).
        if (blog.IsRawHtml && !await CanPublishRawHtmlAsync()) blog.IsRawHtml = false;
        ApplyRawHtmlTitleFallback(blog);

        // A category id that no longer exists (deleted in another tab, stale form) violates the
        // FK on insert and used to surface as an unhandled SqlException -> HTTP 500.
        if (blog.BlogCategoryId.HasValue && await _blogCategoryService.GetCategoryByIdAsync(blog.BlogCategoryId.Value) == null)
        {
            ModelState.AddModelError(nameof(Blog.BlogCategoryId), "The selected category no longer exists. Please choose another one.");
        }

        if (ModelState.IsValid)
        {
            await _blogService.CreateBlogAsync(blog, featuredImage);

            TempData["Success"] = "flash.blog.post.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Categories = new SelectList(await _blogCategoryService.GetAllCategoriesAsync(), "Id", "Name");
        return View(blog);
    }

    [HasPermission(Permissions.Blogs.Edit)]
    public async Task<IActionResult> Edit(int id)
    {
        var blog = await _blogService.GetBlogByIdAsync(id);
        if (blog == null)
        {
            TempData["Error"] = "flash.blog.post.not.found";
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Categories = new SelectList(await _blogCategoryService.GetAllCategoriesAsync(), "Id", "Name");
        return View(blog);
    }

    [HasPermission(Permissions.Blogs.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Blog blog, IFormFile? featuredImage)
    {
        if (id != blog.Id)
        {
            return NotFound();
        }

        var existing = await _blogService.GetBlogByIdAsync(id);
        if (existing == null) return NotFound();

        if (!await CanPublishRawHtmlAsync())
        {
            // Without the high-trust permission a raw-HTML post can be neither edited nor created via edit.
            if (existing.IsRawHtml) return Forbid();
            blog.IsRawHtml = false;
        }

        ApplyRawHtmlTitleFallback(blog);

        if (ModelState.IsValid)
        {
            var updated = await _blogService.UpdateBlogAsync(id, blog, featuredImage);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.blog.post.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Categories = new SelectList(await _blogCategoryService.GetAllCategoriesAsync(), "Id", "Name");
        return View(blog);
    }

    [HasPermission(Permissions.Blogs.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        _logger.LogInformation("Deleting blog post {BlogId} by {User}", id, User.Identity?.Name);

        var deleted = await _blogService.DeleteBlogAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            _logger.LogWarning("Blog post {BlogId} not found for deletion", id);
            TempData["Error"] = "flash.blog.post.not.found";
            return RedirectToAction(nameof(Index));
        }

        _logger.LogInformation("Blog post {BlogId} deleted successfully", id);

        TempData["Success"] = "flash.blog.post.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }

    // Blog Categories Management
    public async Task<IActionResult> Categories(int page = 1)
    {
        const int pageSize = 10;

        var (categories, totalItems) = await _blogCategoryService.GetCategoriesPagedAsync(page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(categories);
    }

    [HasPermission(Permissions.Blogs.Create)]
    public IActionResult CreateCategory()
    {
        return View(new BlogCategory());
    }

    [HasPermission(Permissions.Blogs.Create)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCategory(BlogCategory category)
    {
        if (ModelState.IsValid)
        {
            await _blogCategoryService.CreateCategoryAsync(category);

            TempData["Success"] = "flash.blog.category.created.successfully";
            return RedirectToAction(nameof(Categories));
        }

        return View(category);
    }

    [HasPermission(Permissions.Blogs.Edit)]
    public async Task<IActionResult> EditCategory(int id)
    {
        var category = await _blogCategoryService.GetCategoryByIdAsync(id);
        if (category == null)
        {
            TempData["Error"] = "flash.category.not.found";
            return RedirectToAction(nameof(Categories));
        }

        return View(category);
    }

    [HasPermission(Permissions.Blogs.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCategory(int id, BlogCategory category)
    {
        if (id != category.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _blogCategoryService.UpdateCategoryAsync(id, category);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.blog.category.updated.successfully";
            return RedirectToAction(nameof(Categories));
        }

        return View(category);
    }

    [HasPermission(Permissions.Blogs.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCategory(int id)
    {
        var deleted = await _blogCategoryService.DeleteCategoryAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            TempData["Error"] = "flash.category.not.found";
            return RedirectToAction(nameof(Categories));
        }

        TempData["Success"] = "flash.blog.category.deleted.successfully";
        return RedirectToAction(nameof(Categories));
    }

    private Task<bool> CanPublishRawHtmlAsync() =>
        HttpContext.RequestServices.GetRequiredService<IPermissionService>()
            .HasPermissionAsync(User, Permissions.Blogs.RawHtml);

    // Raw HTML posts don't ask the admin for a Title (the page carries its own
    // heading), but Title is still required by the model, so derive one from
    // the pasted <title> tag when it's missing.
    private void ApplyRawHtmlTitleFallback(Blog blog)
    {
        if (!blog.IsRawHtml || !string.IsNullOrWhiteSpace(blog.Title))
        {
            return;
        }

        var match = System.Text.RegularExpressions.Regex.Match(
            blog.Content ?? string.Empty,
            @"<title[^>]*>([\s\S]*?)</title>",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        blog.Title = match.Success && !string.IsNullOrWhiteSpace(match.Groups[1].Value)
            ? System.Net.WebUtility.HtmlDecode(match.Groups[1].Value.Trim())
            : $"Untitled Post {DateTime.UtcNow:yyyy-MM-dd HH:mm}";

        ModelState.Remove(nameof(Blog.Title));
    }

}
