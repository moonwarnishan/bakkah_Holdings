using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Careers.View, Permissions.Careers.Applications, Permissions.Careers.Manage)]
public class CareersController : Controller
{
    private readonly ICareerService _careerService;

    public CareersController(ICareerService careerService)
    {
        _careerService = careerService;
    }

    [HasPermission(Permissions.Careers.View)]
    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        const int pageSize = 10;

        var (careers, totalItems) = await _careerService.GetCareersPagedAsync(search, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var careerIds = careers.Select(c => c.Id).ToList();
        var applicationCounts = await _careerService.GetApplicationCountsAsync(careerIds);

        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;
        ViewBag.ApplicationCounts = applicationCounts;

        return View(careers);
    }

    [HasPermission(Permissions.Careers.Manage)]
    public IActionResult Create()
    {
        return View(new Career());
    }

    [HasPermission(Permissions.Careers.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Career career)
    {
        if (ModelState.IsValid)
        {
            await _careerService.CreateCareerAsync(career);

            TempData["Success"] = "flash.career.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(career);
    }

    [HasPermission(Permissions.Careers.Manage)]
    public async Task<IActionResult> Edit(int id)
    {
        var career = await _careerService.GetCareerByIdAsync(id);
        if (career == null)
        {
            TempData["Error"] = "flash.career.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(career);
    }

    [HasPermission(Permissions.Careers.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Career career)
    {
        if (id != career.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var success = await _careerService.UpdateCareerAsync(career);
            if (!success)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.career.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(career);
    }

    [HasPermission(Permissions.Careers.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var success = await _careerService.DeleteCareerAsync(id, User.Identity?.Name);
        if (!success)
        {
            TempData["Error"] = "flash.career.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.career.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Careers.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        await _careerService.ToggleCareerStatusAsync(id);
        return RedirectToAction(nameof(Index));
    }

    // Applications
    [HasPermission(Permissions.Careers.Applications)]
    public async Task<IActionResult> Applications(int id)
    {
        var career = await _careerService.GetCareerByIdAsync(id);
        if (career == null)
        {
            TempData["Error"] = "flash.career.not.found";
            return RedirectToAction(nameof(Index));
        }

        var applications = await _careerService.GetApplicationsByCareerAsync(id);

        ViewBag.Career = career;
        return View(applications);
    }

    [HasPermission(Permissions.Careers.Applications)]
    public async Task<IActionResult> ApplicationDetail(int id)
    {
        var application = await _careerService.GetApplicationDetailAsync(id);

        if (application == null)
            return NotFound();

        return View(application);
    }

    [HasPermission(Permissions.Careers.Applications)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateApplicationStatus(int id, string status, string? adminNotes)
    {
        var success = await _careerService.UpdateApplicationStatusAsync(id, status, adminNotes);
        if (success)
        {
            TempData["Success"] = "flash.application.status.updated";
        }
        return RedirectToAction(nameof(ApplicationDetail), new { id });
    }
}
