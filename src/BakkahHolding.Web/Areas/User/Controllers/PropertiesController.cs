using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Filters;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.Properties)]
public class PropertiesController : Controller
{
    private readonly IUserPropertyService _userPropertyService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILocalizer _l;

    public PropertiesController(
        IUserPropertyService userPropertyService,
        UserManager<ApplicationUser> userManager,
        ILocalizer localizer)
    {
        _userPropertyService = userPropertyService;
        _userManager = userManager;
        _l = localizer;
    }

    private async Task<int?> GetOrCreateUserAgentProfileAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return null;

        var profile = await _userPropertyService.EnsureAgentProfileAsync(user.Id, user.Email, user.FirstName, user.LastName, user.PhoneNumber);

        if (profile.IsNewlyCreated && profile.AgentId.HasValue)
        {
            user.AgentProfileId = profile.AgentId;
            await _userManager.UpdateAsync(user);
        }

        return profile.AgentId;
    }

    public async Task<IActionResult> Index(string? search, int? typeId, int page = 1)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        if (!agentId.HasValue)
        {
            TempData["Error"] = "flash.could.not.create.property.owner.profile.please.contact.support";
            return RedirectToAction("Index", "Dashboard");
        }

        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (properties, totalItems) = await _userPropertyService.GetUserPropertiesAsync(agentId.Value, search, typeId, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        // Property limit info
        var limitInfo = await _userPropertyService.GetPropertyLimitInfoAsync(agentId.Value);
        ViewBag.PropertyLimit = limitInfo.Limit;
        ViewBag.PropertyCount = limitInfo.Count;
        ViewBag.CanAddProperty = limitInfo.CanAdd;

        ViewBag.PropertyTypes = await _userPropertyService.GetAllPropertyTypesAsync();
        ViewBag.Search = search;
        ViewBag.TypeId = typeId;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(properties);
    }

    [RequireEmailVerified]
    public async Task<IActionResult> Create()
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        if (!agentId.HasValue)
        {
            TempData["Error"] = "flash.could.not.create.property.owner.profile.please.contact.support";
            return RedirectToAction("Index", "Dashboard");
        }

        // Check property limit
        var limitInfo = await _userPropertyService.GetPropertyLimitInfoAsync(agentId.Value);
        if (!limitInfo.CanAdd)
        {
            TempData["Error"] = $"flash.property.limit.contact|{limitInfo.Limit}";
            return RedirectToAction(nameof(Index));
        }

        await PopulateDropdowns();
        return View(new Property { AgentId = agentId.Value });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequireEmailVerified]
    public async Task<IActionResult> Create(Property property, IFormFile? featuredImage, List<IFormFile>? galleryImages)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        if (!agentId.HasValue)
        {
            TempData["Error"] = "flash.property.owner.profile.not.found";
            return RedirectToAction("Index", "Dashboard");
        }

        // Check property limit
        var limitInfo = await _userPropertyService.GetPropertyLimitInfoAsync(agentId.Value);
        if (!limitInfo.CanAdd)
        {
            TempData["Error"] = $"flash.property.limit|{limitInfo.Limit}";
            return RedirectToAction(nameof(Index));
        }

        if (ModelState.IsValid)
        {
            var user = await _userManager.GetUserAsync(User);

            var created = await _userPropertyService.CreatePropertyAsync(property, agentId.Value, user?.Id, featuredImage, galleryImages);

            if (created.IsActive)
            {
                TempData["Success"] = "flash.property.created.and.published.successfully";
            }
            else
            {
                TempData["Success"] = "flash.property.submitted.successfully.it.will.be.visible.after.admin.approval";
            }
            return RedirectToAction(nameof(Index));
        }

        await PopulateDropdowns();
        return View(property);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        var property = await _userPropertyService.GetPropertyForEditAsync(id, agentId.Value);

        if (property == null)
        {
            TempData["Error"] = "flash.property.not.found.or.you.don.t.have.permission.to.edit.it";
            return RedirectToAction(nameof(Index));
        }

        await PopulateDropdowns();
        return View(property);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Property property, IFormFile? featuredImage)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        if (id != property.Id)
        {
            return NotFound();
        }

        if (!await _userPropertyService.UserOwnsPropertyAsync(id, agentId.Value))
        {
            TempData["Error"] = "flash.property.not.found.or.you.don.t.have.permission.to.edit.it";
            return RedirectToAction(nameof(Index));
        }

        if (ModelState.IsValid)
        {
            await _userPropertyService.UpdatePropertyAsync(id, agentId.Value, property, featuredImage);

            TempData["Success"] = "flash.property.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        await PopulateDropdowns();
        return View(property);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        BakkahHolding.Domain.Entities.Property? property;
        try { property = await _userPropertyService.SoftDeletePropertyAsync(id, agentId.Value, User.Identity?.Name); }
        catch (BakkahHolding.Application.Common.PropertyLockedException)
        {
            TempData["Error"] = _l["dashboards.property.locked"];
            return RedirectToAction(nameof(Index));
        }

        if (property == null)
        {
            TempData["Error"] = "flash.property.not.found.or.you.don.t.have.permission.to.delete.it";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.property.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }

    // Gallery Image Management
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadGalleryImages(int propertyId, List<IFormFile> images)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        var result = await _userPropertyService.UploadGalleryImagesAsync(propertyId, agentId, images);

        if (!result.PropertyFound)
        {
            return Json(new { success = false, message = "Property not found." });
        }

        var uploadedImages = result.UploadedImages.Select(i => new { id = i.Id, path = i.ImagePath }).ToList();

        return Json(new { success = true, images = uploadedImages, message = $"{uploadedImages.Count} image(s) uploaded." });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteGalleryImage(int imageId)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        var deleted = await _userPropertyService.DeleteGalleryImageAsync(imageId, agentId, User.Identity?.Name);

        if (!deleted)
        {
            return Json(new { success = false, message = "Image not found." });
        }

        return Json(new { success = true, message = "Image deleted." });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleImageFeatured(int imageId)
    {
        var agentId = await GetOrCreateUserAgentProfileAsync();
        var isFeatured = await _userPropertyService.ToggleImageFeaturedAsync(imageId, agentId);

        if (isFeatured == null)
        {
            return Json(new { success = false, message = "Image not found." });
        }

        return Json(new { success = true, isFeatured = isFeatured.Value, message = isFeatured.Value ? "Image marked as featured." : "Image unmarked as featured." });
    }

    private async Task PopulateDropdowns()
    {
        ViewBag.PropertyMainTypes = await _userPropertyService.GetActivePropertyMainTypesAsync();
        ViewBag.PropertyTypes = await _userPropertyService.GetActivePropertyTypesAsync();
        ViewBag.PropertyCategories = new SelectList(await _userPropertyService.GetAllPropertyCategoriesAsync(), "Id", "Name");
        ViewBag.Countries = new SelectList(await _userPropertyService.GetActiveCountriesAsync(), "Id", "Name");
    }

    // API endpoint to get states by country (for cascading dropdowns)
    [HttpGet]
    public async Task<IActionResult> GetStatesByCountry(int countryId)
    {
        var states = await _userPropertyService.GetStatesByCountryAsync(countryId);
        return Json(states.Select(s => new { id = s.Id, name = s.Name }));
    }

    // API endpoint to get cities by state (for cascading dropdowns)
    [HttpGet]
    public async Task<IActionResult> GetCitiesByState(int stateId)
    {
        var cities = await _userPropertyService.GetCitiesByStateAsync(stateId);
        return Json(cities.Select(c => new { id = c.Id, name = c.Name }));
    }
}
