using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Marketing.Promotions)]
public class PromotionsController : Controller
{
    private readonly IPromotionService _promotionService;

    public PromotionsController(IPromotionService promotionService)
    {
        _promotionService = promotionService;
    }

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        const int pageSize = 15;

        var (promotions, totalItems, totalPromotions, activePromotions, expiredPromotions) =
            await _promotionService.GetAdminPromotionsAsync(search, page, pageSize);

        ViewBag.TotalPromotions = totalPromotions;
        ViewBag.ActivePromotions = activePromotions;
        ViewBag.ExpiredPromotions = expiredPromotions;

        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(promotions);
    }

    public IActionResult Create()
    {
        return View(new Promotion { StartDate = DateTime.Today, EndDate = DateTime.Today.AddDays(30) });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Promotion model)
    {
        if (ModelState.IsValid)
        {
            await _promotionService.CreateAsync(model, User.Identity?.Name);
            TempData["Success"] = "flash.promotion.created.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var promotion = await _promotionService.GetByIdAsync(id);
        if (promotion == null)
            return NotFound();
        return View(promotion);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Promotion model)
    {
        if (id != model.Id)
            return NotFound();

        if (ModelState.IsValid)
        {
            var updated = await _promotionService.UpdateAsync(id, model, User.Identity?.Name);
            if (!updated)
                return NotFound();

            TempData["Success"] = "flash.promotion.updated.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _promotionService.DeleteAsync(id, User.Identity?.Name);
        if (deleted)
        {
            TempData["Success"] = "flash.promotion.deleted.successfully";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var promotion = await _promotionService.ToggleStatusAsync(id);
        if (promotion != null)
        {
            TempData["Success"] = promotion.IsActive ? "flash.promotion.activated" : "flash.promotion.deactivated";
        }
        return RedirectToAction(nameof(Index));
    }
}
