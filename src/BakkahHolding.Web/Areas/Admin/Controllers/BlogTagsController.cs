using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Blogs.View)]
public class BlogTagsController : Controller
{
    private readonly IBlogTagService _blogTagService;

    public BlogTagsController(IBlogTagService blogTagService)
    {
        _blogTagService = blogTagService;
    }

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        const int pageSize = 10;

        var (tags, totalItems) = await _blogTagService.GetTagsForAdminAsync(search, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(tags);
    }

    [HasPermission(Permissions.Blogs.Create)]
    public IActionResult Create()
    {
        return View(new BlogTag());
    }

    [HasPermission(Permissions.Blogs.Create)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(BlogTag tag)
    {
        if (ModelState.IsValid)
        {
            await _blogTagService.CreateTagAsync(tag);

            TempData["Success"] = "flash.tag.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(tag);
    }

    [HasPermission(Permissions.Blogs.Edit)]
    public async Task<IActionResult> Edit(int id)
    {
        var tag = await _blogTagService.GetTagByIdAsync(id);
        if (tag == null)
        {
            TempData["Error"] = "flash.tag.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(tag);
    }

    [HasPermission(Permissions.Blogs.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, BlogTag tag)
    {
        if (id != tag.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _blogTagService.UpdateTagAsync(id, tag);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.tag.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(tag);
    }

    [HasPermission(Permissions.Blogs.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _blogTagService.DeleteTagAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            TempData["Error"] = "flash.tag.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.tag.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Blogs.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var e = await _blogTagService.GetTagByIdAsync(id);
        if (e == null)
        {
            TempData["Error"] = "flash.tag.not.found";
            return RedirectToAction(nameof(Index));
        }

        e.IsActive = !e.IsActive;
        if (!await _blogTagService.UpdateTagAsync(id, e))
        {
            TempData["Error"] = "flash.tag.not.found";
        }
        else
        {
            TempData["Success"] = "flash.status.updated.successfully";
        }
        return RedirectToAction(nameof(Index));
    }
}
