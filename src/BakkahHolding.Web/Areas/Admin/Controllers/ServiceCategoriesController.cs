using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Marketplace;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Marketplace;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>M6: admin CRUD of service categories (bilingual, image, order, active).</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Services.Catalog)]
public class ServiceCategoriesController : Controller
{
    private readonly IServiceCatalogService _catalog;
    private readonly IImageService _images;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public ServiceCategoriesController(IServiceCatalogService catalog, IImageService images, IAuditLogService audit, ILocalizer localizer)
    {
        _catalog = catalog;
        _images = images;
        _audit = audit;
        _l = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
        => View(await _catalog.GetAllCategoriesAsync());

    [HttpGet]
    public IActionResult Create() => View(new ServiceCategoryForm());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ServiceCategoryForm form, IFormFile? image)
    {
        form.Image = null;
        var (path, error) = await ServiceWebHelpers.UploadImageAsync(_images, image, _l);
        if (error != null) ModelState.AddModelError(nameof(form.Image), error);
        if (!ModelState.IsValid)
        {
            ModelState.LocalizeErrors(_l);
            return View(form);
        }

        form.Id = 0;
        form.Image = path;
        var saved = await _catalog.SaveCategoryAsync(form.ToEntity());
        await _audit.LogAsync("Create", "ServiceCategory", saved.Id.ToString(), $"Service category {saved.NameEn} created");
        TempData["Success"] = _l["shared.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var category = await _catalog.GetCategoryAsync(id);
        if (category == null) return NotFound();
        return View(ServiceCategoryForm.From(category));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ServiceCategoryForm form, IFormFile? image, bool removeImage = false)
    {
        var existing = await _catalog.GetCategoryAsync(id);
        if (existing == null) return NotFound();

        form.Id = id;
        form.Image = existing.Image;
        var (path, error) = await ServiceWebHelpers.UploadImageAsync(_images, image, _l);
        if (error != null) ModelState.AddModelError(nameof(form.Image), error);
        if (!ModelState.IsValid)
        {
            ModelState.LocalizeErrors(_l);
            return View(form);
        }

        if (path != null) form.Image = path;
        else if (removeImage) form.Image = null;

        var saved = await _catalog.SaveCategoryAsync(form.ToEntity());
        if (!string.IsNullOrEmpty(existing.Image) && existing.Image != saved.Image)
            await _images.DeleteImageAsync(existing.Image);
        await _audit.LogAsync("Update", "ServiceCategory", saved.Id.ToString(), $"Service category {saved.NameEn} updated");
        TempData["Success"] = _l["shared.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var existing = await _catalog.GetCategoryAsync(id);
        if (existing == null)
        {
            TempData["Error"] = _l["shared.error.notFound"];
            return RedirectToAction(nameof(Index));
        }
        await _catalog.DeleteCategoryAsync(id, User.Identity?.Name);
        await _audit.LogAsync("Delete", "ServiceCategory", id.ToString(), $"Service category {existing.NameEn} deleted");
        TempData["Success"] = _l["shared.deleted"];
        return RedirectToAction(nameof(Index));
    }
}
