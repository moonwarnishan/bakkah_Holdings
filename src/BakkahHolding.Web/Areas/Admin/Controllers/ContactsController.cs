using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Contacts.View)]
public class ContactsController : Controller
{
    private readonly IContactService _contactService;
    private readonly IContactInboxService _inboxService;
    private readonly UserManager<ApplicationUser> _userManager;

    public ContactsController(IContactService contactService, IContactInboxService inboxService, UserManager<ApplicationUser> userManager)
    {
        _contactService = contactService;
        _inboxService = inboxService;
        _userManager = userManager;
    }

    public async Task<IActionResult> Index(string? search, bool? isRead, int page = 1)
    {
        // LM1: contact messages are leads now; the thread stays reachable on the lead page.
        if (await LeadLegacyRedirect.ToListAsync(this, search) is { } toLeads) return toLeads;

        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var result = await _contactService.GetContactsAsync(search, isRead, page, pageSize);

        ViewBag.Search = search;
        ViewBag.IsRead = isRead;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = result.TotalPages;
        ViewBag.TotalItems = result.TotalItems;
        ViewBag.UnreadCount = result.UnreadCount;

        return View(result.Contacts);
    }

    public async Task<IActionResult> Details(int id)
    {
        if (await LeadLegacyRedirect.ToLeadAsync(this, isConsult: false, legacyId: id) is { } toLead) return toLead;

        var contact = await _contactService.GetContactDetailsAsync(id);
        if (contact == null)
        {
            TempData["Error"] = "flash.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(contact);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAsRead(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: false, legacyId: id) is { } blocked) return blocked;

        await _contactService.MarkAsReadAsync(id);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAsUnread(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: false, legacyId: id) is { } blocked) return blocked;

        await _contactService.MarkAsUnreadAsync(id);
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Contacts.Reply)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reply(int id, string replyMessage, int returnPage = 1)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: false, legacyId: id) is { } blocked) return blocked;

        var admin = await _userManager.GetUserAsync(User);
        var result = await _contactService.ReplyAsync(id, replyMessage,
            admin?.Id, admin != null ? AuditingSignInManager.DisplayName(admin) : User.Identity?.Name ?? "Admin");

        if (!result.ContactFound)
        {
            TempData["Error"] = "flash.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        if (result.Success)
        {
            TempData["ReplySuccess"] = $"flash.contact.reply.sent|{result.RecipientEmail}";
        }
        else
        {
            TempData["ReplyError"] = result.ErrorMessage;
        }

        return RedirectToAction(nameof(Details), new { id, returnPage });
    }

    /// <summary>Checks the mailbox right now for the visitor's email answers.</summary>
    [HasPermission(Permissions.Contacts.Reply)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckReplies(int id, int returnPage = 1)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: false, legacyId: id) is { } blocked) return blocked;

        var result = await _inboxService.SyncAsync(HttpContext.RequestAborted);

        if (!result.Enabled)
            TempData["ReplyError"] = "flash.contact.imap.off";
        else if (!result.Success)
            TempData["ReplyError"] = result.Error;
        else
            TempData["ReplySuccess"] = result.Imported == 0
                ? "flash.contact.mailbox.none"
                : $"flash.contact.mailbox.added|{result.Imported}";

        return RedirectToAction(nameof(Details), new { id, returnPage });
    }

    [HasPermission(Permissions.Contacts.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        if (await LeadLegacyRedirect.GuardWriteAsync(this, isConsult: false, legacyId: id) is { } blocked) return blocked;

        var contact = await _contactService.DeleteContactAsync(id, User.Identity?.Name);
        if (contact == null)
        {
            TempData["Error"] = "flash.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.message.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Contacts.Delete)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSelected([FromBody] List<int> ids)
    {
        if (ids == null || ids.Count == 0)
        {
            return Json(new { success = false, message = "No messages selected." });
        }

        // A viewer who works with leads deletes through the lead page only: rows that are leads (or all rows, when the viewer's
        // lead scope is not "all") are never removed here.
        if (await LeadLegacyRedirect.IsLeadViewerAsync(this))
        {
            var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
            if (scope.Level != BakkahHolding.Application.Interfaces.LeadScopeLevel.All) return Forbid();
            var protectedIds = await LeadLegacyRedirect.ContactsThatAreLeadsAsync(this, ids);
            ids = ids.Where(i => !protectedIds.Contains(i)).ToList();
            if (ids.Count == 0) return Json(new { success = false, message = "Leads are deleted from the lead page." });
        }

        var count = await _contactService.DeleteSelectedAsync(ids, User.Identity?.Name);

        return Json(new { success = true, message = $"{count} message(s) deleted successfully." });
    }
}
