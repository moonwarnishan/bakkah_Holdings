using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Projects.View)]
public class ProjectsController : Controller
{
    private readonly IProjectService _projectService;

    public ProjectsController(IProjectService projectService)
    {
        _projectService = projectService;
    }

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (projects, totalItems) = await _projectService.GetAdminProjectsAsync(search, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(projects);
    }

    [HasPermission(Permissions.Projects.Create)]
    public IActionResult Create()
    {
        return View(new Project());
    }

    [HasPermission(Permissions.Projects.Create)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Project project, IFormFile? featuredImage)
    {
        if (ModelState.IsValid)
        {
            await _projectService.CreateAsync(project, featuredImage);

            TempData["Success"] = "flash.project.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(project);
    }

    [HasPermission(Permissions.Projects.Edit)]
    public async Task<IActionResult> Edit(int id)
    {
        var project = await _projectService.GetProjectByIdAsync(id);
        if (project == null)
        {
            TempData["Error"] = "flash.project.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(project);
    }

    [HasPermission(Permissions.Projects.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Project project, IFormFile? featuredImage)
    {
        if (id != project.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _projectService.UpdateAsync(id, project, featuredImage);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.project.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(project);
    }

    [HasPermission(Permissions.Projects.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _projectService.DeleteAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            TempData["Error"] = "flash.project.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.project.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }
}
