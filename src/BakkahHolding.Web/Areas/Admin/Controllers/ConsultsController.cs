using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Consults.View)]
public class ConsultsController : Controller
{
    private readonly IConsultService _consultService;

    public ConsultsController(IConsultService consultService)
    {
        _consultService = consultService;
    }

    public async Task<IActionResult> Index(ConsultStatus? status, int page = 1)
    {
        // LM1: consultations are leads now (migrated and captured by the lead system).
        if (await LeadLegacyRedirect.ToListAsync(this) is { } toLeads) return toLeads;

        const int pageSize = 10;

        var (consults, totalItems) = await _consultService.GetConsultsPagedAsync(status, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.Status = status;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;
        ViewBag.UnreadCount = await _consultService.GetUnreadCountAsync();

        return View(consults);
    }

    public async Task<IActionResult> Details(int id)
    {
        if (await LeadLegacyRedirect.ToLeadAsync(this, isConsult: true, legacyId: id) is { } toLead) return toLead;

        var consult = await _consultService.GetConsultDetailsAndMarkReadAsync(id);

        if (consult == null)
        {
            TempData["Error"] = "flash.consult.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(consult);
    }

    [HasPermission(Permissions.Consults.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAsRead(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: true, legacyId: id) is { } blocked) return blocked;

        await _consultService.MarkAsReadAsync(id);
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Consults.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAsReplied(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: true, legacyId: id) is { } blocked) return blocked;

        await _consultService.MarkAsRepliedAsync(id);
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Consults.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: true, legacyId: id) is { } blocked) return blocked;

        var success = await _consultService.DeleteConsultAsync(id, User.Identity?.Name);
        if (!success)
        {
            TempData["Error"] = "flash.consult.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.consult.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }
}
