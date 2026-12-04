using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Agent.Controllers;

[Area(AppConstants.Areas.Agent)]
[HasPermission(Permissions.Agent.Properties)]
public class PropertiesController : Controller
{
    private readonly IAgentPropertyService _agentPropertyService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<PropertiesController> _logger;
    private readonly ILocalizer _l;

    public PropertiesController(
        IAgentPropertyService agentPropertyService,
        IUnitOfWork unitOfWork,
        UserManager<ApplicationUser> userManager,
        ILogger<PropertiesController> logger,
        ILocalizer localizer)
    {
        _agentPropertyService = agentPropertyService;
        _unitOfWork = unitOfWork;
        _userManager = userManager;
        _logger = logger;
        _l = localizer;
    }

    private async Task<int?> GetAgentIdAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return null;

        var (agent, wasCreated) = await _agentPropertyService.GetOrCreateAgentProfileAsync(
            user.FirstName, user.LastName, user.Email, user.PhoneNumber);

        if (wasCreated && agent != null)
        {
            user.AgentProfileId = agent.Id;
            await _userManager.UpdateAsync(user);
        }

        return agent?.Id;
    }

    public async Task<IActionResult> Index(string? search, int? typeId, int page = 1)
    {
        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            TempData["Error"] = "flash.agent.profile.not.found.please.contact.support";
            return RedirectToAction("Index", "Dashboard");
        }

        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (properties, totalItems, totalPages) = await _agentPropertyService.GetAgentPropertiesAsync(agentId.Value, search, typeId, page, pageSize);

        // Property limit info
        var limitInfo = await _agentPropertyService.GetPropertyLimitInfoAsync(agentId.Value);
        ViewBag.PropertyLimit = limitInfo.Limit;
        ViewBag.PropertyCount = limitInfo.Count;
        ViewBag.CanAddProperty = limitInfo.CanAdd;

        ViewBag.PropertyTypes = await _unitOfWork.PropertyTypes.GetAllAsync();
        ViewBag.Search = search;
        ViewBag.TypeId = typeId;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(properties);
    }

    public async Task<IActionResult> Create()
    {
        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            TempData["Error"] = "flash.agent.profile.not.found.please.contact.support";
            return RedirectToAction("Index", "Dashboard");
        }

        // Check property limit
        var limitInfo = await _agentPropertyService.GetPropertyLimitInfoAsync(agentId.Value);
        if (!limitInfo.CanAdd)
        {
            TempData["Error"] = $"flash.property.limit.admin|{limitInfo.Limit}";
            return RedirectToAction(nameof(Index));
        }

        await PopulateDropdowns();
        return View(new Property { AgentId = agentId.Value });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Property property, IFormFile? featuredImage, List<IFormFile>? galleryImages)
    {
        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            TempData["Error"] = "flash.agent.profile.not.found";
            return RedirectToAction("Index", "Dashboard");
        }

        // Check property limit
        var limitInfo = await _agentPropertyService.GetPropertyLimitInfoAsync(agentId.Value);
        if (!limitInfo.CanAdd)
        {
            TempData["Error"] = $"flash.property.limit|{limitInfo.Limit}";
            return RedirectToAction(nameof(Index));
        }

        if (ModelState.IsValid)
        {
            var createdByUserId = _userManager.GetUserId(User);
            await _agentPropertyService.CreatePropertyAsync(property, agentId.Value, createdByUserId, featuredImage, galleryImages);

            TempData["Success"] = "flash.property.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        await PopulateDropdowns();
        return View(property);
    }

    public async Task<IActionResult> Edit(int id, int returnPage = 1)
    {
        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        var property = await _agentPropertyService.GetPropertyForEditAsync(id, agentId.Value);

        if (property == null)
        {
            TempData["Error"] = "flash.property.not.found.or.you.don.t.have.permission.to.edit.it";
            return RedirectToAction(nameof(Index));
        }

        ViewBag.ReturnPage = returnPage;
        await PopulateDropdowns();
        return View(property);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Property property, IFormFile? featuredImage, int returnPage = 1)
    {
        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        if (id != property.Id)
        {
            return NotFound();
        }

        if (!await _agentPropertyService.PropertyExistsForAgentAsync(id, agentId.Value))
        {
            TempData["Error"] = "flash.property.not.found.or.you.don.t.have.permission.to.edit.it";
            return RedirectToAction(nameof(Index));
        }

        if (ModelState.IsValid)
        {
            await _agentPropertyService.UpdatePropertyAsync(id, agentId.Value, property, featuredImage);

            TempData["Success"] = "flash.property.updated.successfully";
            return RedirectToAction(nameof(Index), new { page = returnPage });
        }

        ViewBag.ReturnPage = returnPage;
        await PopulateDropdowns();
        return View(property);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        BakkahHolding.Domain.Entities.Property? property;
        try { property = await _agentPropertyService.DeletePropertyAsync(id, agentId.Value, User.Identity?.Name); }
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        try { await _agentPropertyService.ToggleActiveAsync(id, agentId.Value); }
        catch (BakkahHolding.Application.Common.PropertyLockedException) { TempData["Error"] = _l["dashboards.property.locked"]; }

        return RedirectToAction(nameof(Index));
    }

    // Gallery Image Management
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadGalleryImages(int propertyId, List<IFormFile> images)
    {
        var agentId = await GetAgentIdAsync();
        var result = await _agentPropertyService.UploadGalleryImagesAsync(propertyId, agentId, images);

        if (!result.Success)
        {
            return Json(new { success = false, message = result.Message });
        }

        return Json(new
        {
            success = true,
            images = result.Images.Select(i => new { id = i.Id, path = i.Path }),
            message = result.Message
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteGalleryImage(int imageId)
    {
        var agentId = await GetAgentIdAsync();
        var deleted = await _agentPropertyService.DeleteGalleryImageAsync(imageId, agentId, User.Identity?.Name);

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
        var agentId = await GetAgentIdAsync();
        var (success, isFeatured) = await _agentPropertyService.ToggleImageFeaturedAsync(imageId, agentId);

        if (!success)
        {
            return Json(new { success = false, message = "Image not found." });
        }

        return Json(new { success = true, isFeatured, message = isFeatured ? "Image marked as featured." : "Image unmarked as featured." });
    }

    private async Task PopulateDropdowns()
    {
        ViewBag.PropertyMainTypes = await _unitOfWork.PropertyMainTypes.Query().Where(m => m.IsActive).OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ToListAsync();
        ViewBag.PropertyTypes = await _unitOfWork.PropertyTypes.Query().Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync();
        ViewBag.PropertyCategories = new SelectList(await _unitOfWork.PropertyCategories.GetAllAsync(), "Id", "Name");
        ViewBag.Countries = new SelectList(await _unitOfWork.Countries.Query().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync(), "Id", "Name");
    }

    // API endpoint to get states by country (for cascading dropdowns)
    [HttpGet]
    public async Task<IActionResult> GetStatesByCountry(int countryId)
    {
        var states = await _unitOfWork.States.Query()
            .Where(s => s.CountryId == countryId && s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => new { id = s.Id, name = s.Name })
            .ToListAsync();
        return Json(states);
    }

    // API endpoint to get cities by state (for cascading dropdowns)
    [HttpGet]
    public async Task<IActionResult> GetCitiesByState(int stateId)
    {
        var cities = await _unitOfWork.Cities.Query()
            .Where(c => c.StateId == stateId && c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new { id = c.Id, name = c.Name })
            .ToListAsync();
        return Json(cities);
    }
}
