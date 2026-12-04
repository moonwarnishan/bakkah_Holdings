using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Agent.Controllers;

[Area(AppConstants.Areas.Agent)]
[HasPermission(Permissions.Agent.Messages)]
public class MessagesController : Controller
{
    private readonly IAgentMessageService _agentMessageService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<MessagesController> _logger;

    public MessagesController(
        IAgentMessageService agentMessageService,
        IUnitOfWork unitOfWork,
        UserManager<ApplicationUser> userManager,
        ILogger<MessagesController> logger)
    {
        _agentMessageService = agentMessageService;
        _unitOfWork = unitOfWork;
        _userManager = userManager;
        _logger = logger;
    }

    // GET: Agent/Messages
    public async Task<IActionResult> Index(string tab = "inbox", int page = 1)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        const int pageSize = 10;

        var (messages, totalItems, totalPages, unreadCount) = await _agentMessageService.GetMessagesAsync(user.Id, tab, page, pageSize);

        ViewBag.Tab = tab;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;
        ViewBag.UnreadCount = unreadCount;

        return View(messages);
    }

    // GET: Agent/Messages/Conversation/5
    public async Task<IActionResult> Conversation(int id)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var message = await _agentMessageService.GetConversationAndMarkReadAsync(id, user.Id);

        if (message == null)
        {
            TempData["Error"] = "flash.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(message);
    }

    // POST: Agent/Messages/Reply
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reply(int parentMessageId, string content)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var result = await _agentMessageService.SendReplyAsync(
            parentMessageId, content, user.Id, $"{user.FirstName} {user.LastName}", user.Email ?? "");

        switch (result)
        {
            case SendReplyResult.ParentNotFound:
                TempData["Error"] = "flash.original.message.not.found";
                return RedirectToAction(nameof(Index));
            case SendReplyResult.EmptyContent:
                TempData["Error"] = "flash.reply.content.cannot.be.empty";
                return RedirectToAction(nameof(Conversation), new { id = parentMessageId });
            default:
                _logger.LogInformation("Agent {UserId} replied to message {MessageId}", user.Id, parentMessageId);
                TempData["Success"] = "flash.reply.sent.successfully";
                return RedirectToAction(nameof(Conversation), new { id = parentMessageId });
        }
    }

    // GET: Agent/Messages/Compose
    public async Task<IActionResult> Compose(string? receiverId = null, int? propertyId = null)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var model = new ComposeMessageViewModel();

        if (!string.IsNullOrEmpty(receiverId))
        {
            var receiver = await _userManager.FindByIdAsync(receiverId);
            if (receiver != null)
            {
                model.ReceiverId = receiver.Id;
                model.ReceiverName = $"{receiver.FirstName} {receiver.LastName}";
                model.ReceiverEmail = receiver.Email ?? "";
            }
        }

        if (propertyId.HasValue)
        {
            var property = await _unitOfWork.Properties.GetByIdAsync(propertyId.Value);
            if (property != null)
            {
                model.PropertyId = property.Id;
                model.PropertyTitle = property.Title;
                model.Subject = $"Inquiry about: {property.Title}";
            }
        }

        return View(model);
    }

    // POST: Agent/Messages/Compose
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Compose(ComposeMessageViewModel model)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Find receiver
        ApplicationUser? receiver = null;
        if (!string.IsNullOrEmpty(model.ReceiverId))
        {
            receiver = await _userManager.FindByIdAsync(model.ReceiverId);
        }
        else if (!string.IsNullOrEmpty(model.ReceiverEmail))
        {
            receiver = await _userManager.FindByEmailAsync(model.ReceiverEmail);
        }

        if (receiver == null)
        {
            ModelState.AddModelError("ReceiverEmail", "Recipient not found.");
            return View(model);
        }

        await _agentMessageService.SendMessageAsync(
            model.Subject,
            model.Content,
            user.Id,
            $"{user.FirstName} {user.LastName}",
            user.Email ?? "",
            receiver.Id,
            $"{receiver.FirstName} {receiver.LastName}",
            receiver.Email ?? "",
            model.PropertyId);

        _logger.LogInformation("Agent {UserId} sent message to {ReceiverId}", user.Id, receiver.Id);

        TempData["Success"] = "flash.message.sent.successfully";
        return RedirectToAction(nameof(Index), new { tab = "sent" });
    }

    // POST: Agent/Messages/Delete/5
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var deleted = await _agentMessageService.DeleteMessageAsync(id, user.Id, user.Email);

        if (!deleted)
        {
            TempData["Error"] = "flash.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        _logger.LogInformation("Agent {UserId} deleted message {MessageId}", user.Id, id);

        TempData["Success"] = "flash.message.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }
}

public class ComposeMessageViewModel
{
    public string? ReceiverId { get; set; }
    public string ReceiverName { get; set; } = string.Empty;
    public string ReceiverEmail { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int? PropertyId { get; set; }
    public string? PropertyTitle { get; set; }
}
