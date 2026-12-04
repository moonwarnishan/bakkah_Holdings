using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Faqs.View)]
public class FAQsController : Controller
{
    private readonly IFAQService _faqService;

    public FAQsController(IFAQService faqService)
    {
        _faqService = faqService;
    }

    public async Task<IActionResult> Index(int? categoryId, int page = 1)
    {
        const int pageSize = 10;

        var (faqs, totalItems) = await _faqService.GetFAQsPagedAsync(categoryId, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Categories = await _faqService.GetAllCategoriesOrderedAsync();
        ViewBag.CategoryId = categoryId;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(faqs);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    public async Task<IActionResult> Create()
    {
        ViewBag.Categories = new SelectList(await _faqService.GetCategoriesForSelectAsync(), "Id", "Name");
        return View(new FAQ());
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FAQ faq)
    {
        if (ModelState.IsValid)
        {
            await _faqService.CreateFAQAsync(faq);

            TempData["Success"] = "flash.faq.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Categories = new SelectList(await _faqService.GetCategoriesForSelectAsync(), "Id", "Name");
        return View(faq);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    public async Task<IActionResult> Edit(int id)
    {
        var faq = await _faqService.GetFAQByIdAsync(id);
        if (faq == null)
        {
            TempData["Error"] = "flash.faq.not.found";
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Categories = new SelectList(await _faqService.GetCategoriesForSelectAsync(), "Id", "Name");
        return View(faq);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, FAQ faq)
    {
        if (id != faq.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var success = await _faqService.UpdateFAQAsync(faq);
            if (!success)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.faq.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        ViewBag.Categories = new SelectList(await _faqService.GetCategoriesForSelectAsync(), "Id", "Name");
        return View(faq);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var success = await _faqService.DeleteFAQAsync(id, User.Identity?.Name);
        if (!success)
        {
            TempData["Error"] = "flash.faq.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.faq.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }

    // FAQ Categories
    public async Task<IActionResult> Categories(int page = 1)
    {
        const int pageSize = 10;

        var (categories, totalItems) = await _faqService.GetCategoriesPagedAsync(page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(categories);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    public IActionResult CreateCategory()
    {
        return View(new FAQCategory());
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCategory(FAQCategory category)
    {
        if (ModelState.IsValid)
        {
            await _faqService.CreateCategoryAsync(category);

            TempData["Success"] = "flash.faq.category.created.successfully";
            return RedirectToAction(nameof(Categories));
        }

        return View(category);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    public async Task<IActionResult> EditCategory(int id)
    {
        var category = await _faqService.GetCategoryByIdAsync(id);
        if (category == null)
        {
            TempData["Error"] = "flash.category.not.found";
            return RedirectToAction(nameof(Categories));
        }

        return View(category);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCategory(int id, FAQCategory category)
    {
        if (id != category.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var success = await _faqService.UpdateCategoryAsync(category);
            if (!success)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.faq.category.updated.successfully";
            return RedirectToAction(nameof(Categories));
        }

        return View(category);
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCategory(int id)
    {
        var success = await _faqService.DeleteCategoryAsync(id, User.Identity?.Name);
        if (!success)
        {
            TempData["Error"] = "flash.category.not.found";
            return RedirectToAction(nameof(Categories));
        }

        TempData["Success"] = "flash.faq.category.deleted.successfully";
        return RedirectToAction(nameof(Categories));
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var e = await _faqService.GetFAQByIdAsync(id);
        if (e == null)
        {
            TempData["Error"] = "flash.not.found";
            return RedirectToAction(nameof(Index));
        }

        e.IsActive = !e.IsActive;
        if (!await _faqService.UpdateFAQAsync(e))
        {
            TempData["Error"] = "flash.not.found";
        }
        else
        {
            TempData["Success"] = "flash.status.updated.successfully";
        }
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Faqs.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCategoryStatus(int id)
    {
        var e = await _faqService.GetCategoryByIdAsync(id);
        if (e == null)
        {
            TempData["Error"] = "flash.not.found";
            return RedirectToAction(nameof(Categories));
        }

        e.IsActive = !e.IsActive;
        if (!await _faqService.UpdateCategoryAsync(e))
        {
            TempData["Error"] = "flash.not.found";
        }
        else
        {
            TempData["Success"] = "flash.status.updated.successfully";
        }
        return RedirectToAction(nameof(Categories));
    }
}
