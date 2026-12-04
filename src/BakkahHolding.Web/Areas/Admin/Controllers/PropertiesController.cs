using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Properties.View)]
public class PropertiesController : Controller
{
    // These actions edit/delete/flag ANY listing with no ownership check. They are guarded by the
    // properties.* permissions (Admin and other back-office roles only). Agents and customers have their own
    // ownership-checked Properties areas (/Agent/Properties, /User/Properties) and get the branded 403 here.

    private readonly IPropertyService _propertyService;
    private readonly ILocationService _locationService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<PropertiesController> _logger;
    private readonly UserManager<ApplicationUser> _userManager;

    public PropertiesController(
        IPropertyService propertyService,
        ILocationService locationService,
        IUnitOfWork unitOfWork,
        ILogger<PropertiesController> logger,
        UserManager<ApplicationUser> userManager)
    {
        _propertyService = propertyService;
        _locationService = locationService;
        _unitOfWork = unitOfWork;
        _logger = logger;
        _userManager = userManager;
    }

    public async Task<IActionResult> Index(string? search, int? typeId, int? categoryId, int page = 1)
    {
        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (properties, totalItems, totalPages) = await _propertyService.GetAdminPagedAsync(search, typeId, categoryId, page, pageSize);

        ViewBag.PropertyTypes = await _unitOfWork.PropertyTypes.GetAllAsync();
        ViewBag.PropertyCategories = await _unitOfWork.PropertyCategories.GetAllAsync();
        ViewBag.Search = search;
        ViewBag.TypeId = typeId;
        ViewBag.CategoryId = categoryId;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(properties);
    }

    [HasPermission(Permissions.Properties.Create)]
    public async Task<IActionResult> Create()
    {
        await PopulateDropdowns();
        return View(new Property());
    }

    [HasPermission(Permissions.Properties.Create)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Property property, IFormFile? featuredImage, List<IFormFile>? galleryImages)
    {
        _logger.LogInformation("Creating new property: {Title} by {User}", property.Title, User.Identity?.Name);

        if (ModelState.IsValid)
        {
            try
            {
                var created = await _propertyService.CreateAdminPropertyAsync(property, featuredImage, galleryImages, _userManager.GetUserId(User));

                _logger.LogInformation("Property created successfully: {PropertyId} - {Title}", created.Id, created.Title);

                TempData["Success"] = "flash.property.created.successfully";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating property: {Title}", property.Title);
                TempData["Error"] = "flash.an.error.occurred.while.creating.the.property";
            }
        }

        await PopulateDropdowns();
        return View(property);
    }

    [HasPermission(Permissions.Properties.Edit)]
    public async Task<IActionResult> Edit(int id, int returnPage = 1)
    {
        ViewBag.ReturnPage = returnPage;
        var property = await _propertyService.GetPropertyForEditAsync(id);

        if (property == null)
        {
            TempData["Error"] = "flash.property.not.found";
            return RedirectToAction(nameof(Index));
        }

        await PopulateDropdowns();
        return View(property);
    }

    [HasPermission(Permissions.Properties.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Property property, IFormFile? featuredImage, int returnPage = 1)
    {
        if (id != property.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _propertyService.UpdateAdminPropertyAsync(id, property, featuredImage);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.property.updated.successfully";
            return RedirectToAction(nameof(Index), new { page = returnPage });
        }

        await PopulateDropdowns();
        return View(property);
    }

    [HasPermission(Permissions.Properties.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        _logger.LogInformation("Deleting property {PropertyId} by {User}", id, User.Identity?.Name);

        bool deleted;
        try { deleted = await _propertyService.SoftDeletePropertyAsync(id, User.Identity?.Name); }
        catch (BakkahHolding.Application.Common.PropertyLockedException)
        {
            // Bookings, installment plans or leases still reference this property: deleting it would hide money records.
            TempData["Error"] = "dashboards.property.locked";
            return RedirectToAction(nameof(Index));
        }
        if (!deleted)
        {
            _logger.LogWarning("Property {PropertyId} not found for deletion", id);
            TempData["Error"] = "flash.property.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.property.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Properties.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleFeatured(int id)
    {
        await _propertyService.ToggleFeaturedAsync(id);
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Properties.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        await _propertyService.ToggleActiveAsync(id);
        return RedirectToAction(nameof(Index));
    }

    // Gallery Image Management
    [HasPermission(Permissions.Properties.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadGalleryImages(int propertyId, List<IFormFile> images)
    {
        var (found, uploadedImages) = await _propertyService.UploadGalleryImagesAsync(propertyId, images);
        if (!found)
        {
            return Json(new { success = false, message = "Property not found." });
        }

        return Json(new { success = true, images = uploadedImages, message = $"{uploadedImages.Count} image(s) uploaded successfully." });
    }

    [HasPermission(Permissions.Properties.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteGalleryImage(int imageId)
    {
        var deleted = await _propertyService.SoftDeleteGalleryImageAsync(imageId, User.Identity?.Name);
        if (!deleted)
        {
            return Json(new { success = false, message = "Image not found." });
        }

        return Json(new { success = true, message = "Image deleted successfully." });
    }

    [HasPermission(Permissions.Properties.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleImageFeatured(int imageId)
    {
        var (found, isFeatured) = await _propertyService.ToggleImageFeaturedAsync(imageId);
        if (!found)
        {
            return Json(new { success = false, message = "Image not found." });
        }

        return Json(new { success = true, isFeatured, message = isFeatured ? "Image marked as featured." : "Image unmarked as featured." });
    }

    [HasPermission(Permissions.Properties.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReorderGalleryImages(int propertyId, List<int> imageIds)
    {
        await _propertyService.ReorderGalleryImagesAsync(propertyId, imageIds);
        return Json(new { success = true, message = "Order updated successfully." });
    }

    private async Task PopulateDropdowns(int? countryId = null, int? stateId = null)
    {
        var data = await _propertyService.GetDropdownDataAsync(countryId, stateId);

        ViewBag.PropertyMainTypes = data.PropertyMainTypes;
        ViewBag.PropertyTypes = data.PropertyTypes;
        ViewBag.PropertyCategories = new SelectList(data.PropertyCategories, "Id", "Name");
        ViewBag.Agents = new SelectList(data.Agents, "Id", "Name");
        ViewBag.Countries = new SelectList(data.Countries, "Id", "Name");

        ViewBag.States = countryId.HasValue
            ? new SelectList(data.States, "Id", "Name")
            : new SelectList(Enumerable.Empty<SelectListItem>());

        ViewBag.Cities = stateId.HasValue
            ? new SelectList(data.Cities, "Id", "Name")
            : new SelectList(Enumerable.Empty<SelectListItem>());
    }

    // API endpoint to get states by country
    [HasPermission(Permissions.Properties.Create, Permissions.Properties.Edit)]
    [HttpGet]
    public async Task<IActionResult> GetStatesByCountry(int countryId)
    {
        var states = await _locationService.GetActiveStatesByCountryAsync(countryId);
        return Json(states.Select(s => new { id = s.Id, name = s.Name }));
    }

    // API endpoint to get cities by state
    [HasPermission(Permissions.Properties.Create, Permissions.Properties.Edit)]
    [HttpGet]
    public async Task<IActionResult> GetCitiesByState(int stateId)
    {
        var cities = await _locationService.GetActiveCitiesByStateAsync(stateId);
        return Json(cities.Select(c => new { id = c.Id, name = c.Name }));
    }
}
