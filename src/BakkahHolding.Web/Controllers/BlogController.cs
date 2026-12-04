using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class BlogController : Controller
{
    private readonly IBlogService _blogService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<BlogController> _logger;

    public BlogController(IBlogService blogService, IUnitOfWork unitOfWork, ILogger<BlogController> logger)
    {
        _blogService = blogService;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    private const int PageSize = 9;

    public async Task<IActionResult> Index(int page = 1, string? q = null)
    {
        if (page < 1) page = 1;

        var (blogs, totalCount) = await _blogService.GetPublishedBlogsPagedAsync(page, PageSize, q);
        ViewBag.Search = q?.Trim();
        ViewBag.TotalCount = totalCount;
        ViewBag.Categories = await _unitOfWork.BlogCategories.FindAsync(c => c.IsActive);
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(totalCount / (double)PageSize);
        return View(blogs);
    }

    // "id" is bound positionally by the default {controller}/{action}/{id?} route, but it
    // carries the blog's slug, not its numeric Id — blog details are addressed by slug only.
    public async Task<IActionResult> Details(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return NotFound();

        var blog = await _blogService.GetBlogBySlugAsync(id.Trim());

        // Older links (e.g. the user dashboard) used the numeric Id: send them to the slug URL.
        if (blog == null && int.TryParse(id, out var numericId))
        {
            var byId = await _blogService.GetBlogByIdAsync(numericId);
            if (byId != null && byId.IsPublished && !string.IsNullOrWhiteSpace(byId.Slug))
                return RedirectToActionPermanent(nameof(Details), new { id = byId.Slug });
        }

        if (blog == null || !blog.IsPublished)
            return NotFound();

        // The view counter is best-effort: a transient DB error here must not turn a perfectly
        // readable article into an HTTP 500.
        try
        {
            await _blogService.IncrementViewCountAsync(blog.Id);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not increment view count for blog {BlogId}", blog.Id);
        }

        ViewBag.RecentBlogs = await _blogService.GetLatestBlogsAsync(5);
        ViewBag.Categories = await _unitOfWork.BlogCategories.FindAsync(c => c.IsActive);
        return View(blog);
    }

    // Serves a raw-HTML post as its own standalone document (its own <html>/<head>/<body>,
    // <style> and <script>), loaded into an iframe from Details.cshtml. This has to be a
    // real separate document (not a fragment injected into the site's page) because the
    // file's dark theme/fonts/colors are set on the `body` selector and `:root` variables —
    // stripping the outer <html>/<body> wrapper (as happens with innerHTML/<template>
    // fragment parsing) drops that styling entirely.
    public async Task<IActionResult> RawContent(int id)
    {
        var blog = await _blogService.GetBlogByIdAsync(id);
        if (blog == null || !blog.IsPublished || !blog.IsRawHtml)
            return NotFound();

        var html = blog.Content ?? string.Empty;

        // Untrusted, author-supplied markup: serve it in an opaque origin (CSP sandbox without
        // allow-same-origin) so its scripts can never reach the site's cookies or admin endpoints.
        // The page nonce is deliberately NOT injected. Scripts run only inside the sandbox.
        Response.Headers["Content-Security-Policy"] = "sandbox allow-scripts allow-popups allow-popups-to-escape-sandbox";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";

        return Content(html, "text/html");
    }

    public async Task<IActionResult> Category(int id, int page = 1)
    {
        if (page < 1) page = 1;

        var (blogs, totalCount) = await _blogService.GetBlogsByCategoryPagedAsync(id, page, PageSize);
        ViewBag.Categories = await _unitOfWork.BlogCategories.FindAsync(c => c.IsActive);
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(totalCount / (double)PageSize);
        ViewBag.CategoryId = id;
        ViewBag.TotalCount = totalCount;
        return View("Index", blogs);
    }
}
