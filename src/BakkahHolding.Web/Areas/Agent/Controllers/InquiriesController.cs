using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Agent.Controllers;

[Area(AppConstants.Areas.Agent)]
[HasPermission(Permissions.Agent.Inquiries)]
public class InquiriesController : Controller
{
    private readonly IAgentInquiryService _agentInquiryService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<InquiriesController> _logger;

    public InquiriesController(
        IAgentInquiryService agentInquiryService,
        UserManager<ApplicationUser> userManager,
        ILogger<InquiriesController> logger)
    {
        _agentInquiryService = agentInquiryService;
        _userManager = userManager;
        _logger = logger;
    }

    private async Task<int?> GetAgentIdAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return null;

        var (agent, wasCreated) = await _agentInquiryService.GetOrCreateAgentProfileAsync(
            user.FirstName, user.LastName, user.Email, user.PhoneNumber);

        if (wasCreated)
        {
            _logger.LogInformation("Creating agent profile for user {UserId} with email {Email}", user.Id, user.Email);

            user.AgentProfileId = agent.Id;
            await _userManager.UpdateAsync(user);

            _logger.LogInformation("Agent profile created with ID {AgentId} for user {UserId}", agent.Id, user.Id);
        }

        return agent.Id;
    }

    public async Task<IActionResult> Index(bool? isRead, int page = 1)
    {
        // LM1: inquiries are leads now (an agent sees the leads inside their permission scope).
        if (await LeadLegacyRedirect.ToListAsync(this) is { } toLeads) return toLeads;

        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            TempData["Error"] = "flash.agent.profile.not.found";
            return RedirectToAction("Index", "Dashboard");
        }

        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (inquiries, totalItems, totalPages) = await _agentInquiryService.GetInquiriesAsync(agentId.Value, isRead, page, pageSize);

        ViewBag.IsRead = isRead;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(inquiries);
    }

    public async Task<IActionResult> Details(int id)
    {
        if (await LeadLegacyRedirect.ToLeadAsync(this, isConsult: false, legacyId: id) is { } toLead) return toLead;

        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        var inquiry = await _agentInquiryService.GetInquiryAndMarkReadAsync(id, agentId.Value);

        if (inquiry == null)
        {
            TempData["Error"] = "flash.inquiry.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(inquiry);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAsRead(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: false, legacyId: id) is { } blocked) return blocked;

        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        await _agentInquiryService.MarkAsReadAsync(id, agentId.Value);

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: false, legacyId: id) is { } blocked) return blocked;

        var agentId = await GetAgentIdAsync();
        if (!agentId.HasValue)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        var deleted = await _agentInquiryService.DeleteInquiryAsync(id, agentId.Value, User.Identity?.Name);

        if (!deleted)
        {
            TempData["Error"] = "flash.inquiry.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.inquiry.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }
}
