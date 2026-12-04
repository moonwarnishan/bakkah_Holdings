using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Campaigns.View)]
public class CampaignsController : Controller
{
    private readonly ICampaignService _campaignService;

    public CampaignsController(ICampaignService campaignService)
    {
        _campaignService = campaignService;
    }

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        const int pageSize = 15;

        var (campaigns, totalItems, totalCampaigns, activeCampaigns, scheduledCampaigns) =
            await _campaignService.GetAdminCampaignsAsync(search, page, pageSize);

        ViewBag.TotalCampaigns = totalCampaigns;
        ViewBag.ActiveCampaigns = activeCampaigns;
        ViewBag.ScheduledCampaigns = scheduledCampaigns;

        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(campaigns);
    }

    [HasPermission(Permissions.Campaigns.Manage)]
    public IActionResult Create()
    {
        return View(new Campaign { StartDate = DateTime.Today, EndDate = DateTime.Today.AddDays(30) });
    }

    [HasPermission(Permissions.Campaigns.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Campaign model)
    {
        if (ModelState.IsValid)
        {
            await _campaignService.CreateAsync(model, User.Identity?.Name);
            TempData["Success"] = "flash.campaign.created.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    [HasPermission(Permissions.Campaigns.Manage)]
    public async Task<IActionResult> Edit(int id)
    {
        var campaign = await _campaignService.GetByIdAsync(id);
        if (campaign == null)
            return NotFound();
        return View(campaign);
    }

    [HasPermission(Permissions.Campaigns.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Campaign model)
    {
        if (id != model.Id)
            return NotFound();

        if (ModelState.IsValid)
        {
            var updated = await _campaignService.UpdateAsync(id, model, User.Identity?.Name);
            if (!updated)
                return NotFound();

            TempData["Success"] = "flash.campaign.updated.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    [HasPermission(Permissions.Campaigns.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _campaignService.DeleteAsync(id, User.Identity?.Name);
        if (deleted)
        {
            TempData["Success"] = "flash.campaign.deleted.successfully";
        }
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Campaigns.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var campaign = await _campaignService.ToggleStatusAsync(id);
        if (campaign != null)
        {
            TempData["Success"] = campaign.IsActive ? "flash.campaign.activated" : "flash.campaign.deactivated";
        }
        return RedirectToAction(nameof(Index));
    }
}
