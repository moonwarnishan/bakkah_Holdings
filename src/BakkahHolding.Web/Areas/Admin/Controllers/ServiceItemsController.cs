using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Marketplace;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Marketplace;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>M6: admin CRUD of service items (bilingual content, price type, image, active, featured, order).</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Services.Catalog)]
public class ServiceItemsController : Controller
{
    private readonly IServiceCatalogService _catalog;
    private readonly IImageService _images;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public ServiceItemsController(IServiceCatalogService catalog, IImageService images, IAuditLogService audit, ILocalizer localizer)
    {
        _catalog = catalog;
        _images = images;
        _audit = audit;
        _l = localizer;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? categoryId, string? q, int page = 1)
    {
        var result = await _catalog.SearchItemsAsync(categoryId, q, page, AppConstants.Pagination.DefaultPageSize);
        return View(new ServiceItemsIndexModel
        {
            Page = result,
            Categories = await _catalog.GetAllCategoriesAsync(),
            CategoryId = categoryId,
            Query = q
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(int? categoryId)
    {
        await LoadCategoriesAsync();
        return View(new ServiceItemForm { ServiceCategoryId = categoryId ?? 0 });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ServiceItemForm form, IFormFile? image)
    {
        form.Image = null;
        var (path, error) = await ServiceWebHelpers.UploadImageAsync(_images, image, _l);
        if (error != null) ModelState.AddModelError(nameof(form.Image), error);
        ValidatePrice(form);
        if (!ModelState.IsValid)
        {
            ModelState.LocalizeErrors(_l);
            await LoadCategoriesAsync();
            return View(form);
        }

        form.Id = 0;
        form.Image = path;
        var saved = await _catalog.SaveItemAsync(form.ToEntity());
        await _audit.LogAsync("Create", "ServiceItem", saved.Id.ToString(), $"Service {saved.NameEn} created");
        TempData["Success"] = _l["shared.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var item = await _catalog.GetItemAsync(id);
        if (item == null) return NotFound();
        await LoadCategoriesAsync();
        return View(ServiceItemForm.From(item));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ServiceItemForm form, IFormFile? image, bool removeImage = false)
    {
        var existing = await _catalog.GetItemAsync(id);
        if (existing == null) return NotFound();

        form.Id = id;
        form.Image = existing.Image;
        var (path, error) = await ServiceWebHelpers.UploadImageAsync(_images, image, _l);
        if (error != null) ModelState.AddModelError(nameof(form.Image), error);
        ValidatePrice(form);
        if (!ModelState.IsValid)
        {
            ModelState.LocalizeErrors(_l);
            await LoadCategoriesAsync();
            return View(form);
        }

        if (path != null) form.Image = path;
        else if (removeImage) form.Image = null;

        var saved = await _catalog.SaveItemAsync(form.ToEntity());
        if (!string.IsNullOrEmpty(existing.Image) && existing.Image != saved.Image)
            await _images.DeleteImageAsync(existing.Image);
        await _audit.LogAsync("Update", "ServiceItem", saved.Id.ToString(), $"Service {saved.NameEn} updated");
        TempData["Success"] = _l["shared.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var existing = await _catalog.GetItemAsync(id);
        if (existing == null)
        {
            TempData["Error"] = _l["shared.error.notFound"];
            return RedirectToAction(nameof(Index));
        }
        await _catalog.DeleteItemAsync(id, User.Identity?.Name);
        await _audit.LogAsync("Delete", "ServiceItem", id.ToString(), $"Service {existing.NameEn} deleted");
        TempData["Success"] = _l["shared.deleted"];
        return RedirectToAction(nameof(Index));
    }

    private void ValidatePrice(ServiceItemForm form)
    {
        if (form.PriceType != ServicePriceType.Quote && form.BasePrice is not > 0)
            ModelState.AddModelError(nameof(form.BasePrice), "services.val.priceRequired");
    }

    private async Task LoadCategoriesAsync()
    {
        var categories = await _catalog.GetAllCategoriesAsync();
        ViewBag.Categories = categories
            .Select(c => new SelectListItem(c.NameBn != null && _l.IsBangla ? c.NameBn : c.NameEn, c.Id.ToString()))
            .ToList();
    }
}
