using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Agents.View)]
public class AgentsController : Controller
{
    private readonly IAgentService _agentService;

    public AgentsController(IAgentService agentService)
    {
        _agentService = agentService;
    }

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (agents, totalItems) = await _agentService.GetAdminAgentsAsync(search, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(agents);
    }

    [HasPermission(Permissions.Agents.Create)]
    public IActionResult Create()
    {
        return View(new BakkahHolding.Domain.Entities.Agent());
    }

    [HasPermission(Permissions.Agents.Create)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(BakkahHolding.Domain.Entities.Agent agent, IFormFile? photo)
    {
        if (ModelState.IsValid)
        {
            await _agentService.CreateAsync(agent, photo);

            TempData["Success"] = "flash.agent.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(agent);
    }

    [HasPermission(Permissions.Agents.Edit)]
    public async Task<IActionResult> Edit(int id)
    {
        var agent = await _agentService.GetByIdForAdminAsync(id);
        if (agent == null)
        {
            TempData["Error"] = "flash.agent.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(agent);
    }

    [HasPermission(Permissions.Agents.Edit)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, BakkahHolding.Domain.Entities.Agent agent, IFormFile? photo)
    {
        if (id != agent.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _agentService.UpdateAsync(id, agent, photo);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.agent.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(agent);
    }

    [HasPermission(Permissions.Agents.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _agentService.DeleteAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            TempData["Error"] = "flash.agent.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.agent.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }
}
