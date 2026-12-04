using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

// Create/Edit action parameters here must NOT be named "area" - it collides with
// ASP.NET Core's own "area" route value (from [Area(...)] below), which silently
// breaks model binding for the parameter (id/Name/etc. all come back empty/default
// instead of the submitted form values, with no error). This is what let a
// FeaturedArea with a blank Name get created in the first place, and made Edit's
// own `id != model.Id` check start returning 404 once Name became required.
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Marketing.FeaturedAreas)]
public class FeaturedAreasController : Controller
{
    private readonly IFeaturedAreaService _featuredAreaService;

    public FeaturedAreasController(IFeaturedAreaService featuredAreaService)
    {
        _featuredAreaService = featuredAreaService;
    }

    public async Task<IActionResult> Index()
    {
        var areas = await _featuredAreaService.GetAllOrderedAsync();
        return View(areas);
    }

    public IActionResult Create()
    {
        return View(new FeaturedArea());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FeaturedArea model, IFormFile? image)
    {
        if (ModelState.IsValid)
        {
            await _featuredAreaService.CreateAsync(model, image);
            TempData["Success"] = "flash.featured.area.added.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var area = await _featuredAreaService.GetByIdAsync(id);
        if (area == null) return NotFound();
        return View(area);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, FeaturedArea model, IFormFile? image)
    {
        if (id != model.Id) return NotFound();

        if (ModelState.IsValid)
        {
            var updated = await _featuredAreaService.UpdateAsync(id, model, image);
            if (!updated) return NotFound();

            TempData["Success"] = "flash.featured.area.updated.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _featuredAreaService.DeleteAsync(id, User.Identity?.Name);
        if (deleted)
        {
            TempData["Success"] = "flash.featured.area.deleted.successfully";
        }
        return RedirectToAction(nameof(Index));
    }
}
