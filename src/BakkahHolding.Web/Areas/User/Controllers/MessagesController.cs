using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Filters;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.Messages)]
public class MessagesController : Controller
{
    private readonly IUserMessageService _userMessageService;
    private readonly UserManager<ApplicationUser> _userManager;

    public MessagesController(
        IUserMessageService userMessageService,
        UserManager<ApplicationUser> userManager)
    {
        _userMessageService = userMessageService;
        _userManager = userManager;
    }

    // GET: User/Messages
    [RequireEmailVerified]
    public async Task<IActionResult> Index(string tab = "inbox", int page = 1)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        const int pageSize = 10;

        var result = await _userMessageService.GetInboxAsync(user.Id, tab, page, pageSize);

        ViewBag.Tab = tab;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = result.TotalPages;
        ViewBag.TotalItems = result.TotalItems;
        ViewBag.UnreadCount = result.UnreadCount;

        return View(result.Messages);
    }

    // GET: User/Messages/Conversation/5
    public async Task<IActionResult> Conversation(int id)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var message = await _userMessageService.GetConversationAndMarkReadAsync(id, user.Id);

        if (message == null)
        {
            TempData["Error"] = "flash.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(message);
    }

    // POST: User/Messages/Reply
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reply(int parentMessageId, string content)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var result = await _userMessageService.AddReplyAsync(parentMessageId, user.Id, $"{user.FirstName} {user.LastName}", user.Email ?? "", content);

        if (result.ParentNotFound)
        {
            TempData["Error"] = "flash.original.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        if (result.ContentEmpty)
        {
            TempData["Error"] = "flash.reply.content.cannot.be.empty";
            return RedirectToAction(nameof(Conversation), new { id = parentMessageId });
        }

        TempData["Success"] = "flash.reply.sent.successfully";
        return RedirectToAction(nameof(Conversation), new { id = parentMessageId });
    }

    // GET: User/Messages/ContactAgent/5 (Send message to an agent)
    public async Task<IActionResult> ContactAgent(int agentId, int? propertyId = null)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var agent = await _userMessageService.GetAgentByIdAsync(agentId);
        if (agent == null)
        {
            TempData["Error"] = "flash.agent.not.found";
            return RedirectToAction(nameof(Index));
        }

        // Find the user account associated with this agent
        var agentUser = await _userManager.Users
            .FirstOrDefaultAsync(u => u.Email == agent.Email);

        var model = new UserComposeMessageViewModel
        {
            ReceiverId = agentUser?.Id ?? "",
            ReceiverName = agent.Name,
            ReceiverEmail = agent.Email ?? "",
            AgentId = agentId
        };

        if (propertyId.HasValue)
        {
            var property = await _userMessageService.GetPropertyAsync(propertyId.Value);
            if (property != null)
            {
                model.PropertyId = property.Id;
                model.PropertyTitle = property.Title;
                model.Subject = $"Inquiry about: {property.Title}";
            }
        }

        return View("Compose", model);
    }

    // GET: User/Messages/Compose
    public async Task<IActionResult> Compose(string? receiverId = null, int? propertyId = null)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var model = new UserComposeMessageViewModel();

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
            var property = await _userMessageService.GetPropertyWithAgentAsync(propertyId.Value);
            if (property != null)
            {
                model.PropertyId = property.Id;
                model.PropertyTitle = property.Title;
                model.Subject = $"Inquiry about: {property.Title}";

                // Auto-fill agent info if property has an agent
                if (property.Agent != null && string.IsNullOrEmpty(model.ReceiverId))
                {
                    var agentUser = await _userManager.Users
                        .FirstOrDefaultAsync(u => u.Email == property.Agent.Email);
                    if (agentUser != null)
                    {
                        model.ReceiverId = agentUser.Id;
                        model.ReceiverName = property.Agent.Name;
                        model.ReceiverEmail = property.Agent.Email ?? "";
                    }
                }
            }
        }

        return View(model);
    }

    // POST: User/Messages/Compose
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Compose(UserComposeMessageViewModel model)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Collect all receiver IDs
        var receiverIds = new List<string>();

        // Add from ReceiverIds list (multiple selection)
        if (model.ReceiverIds != null && model.ReceiverIds.Any())
        {
            receiverIds.AddRange(model.ReceiverIds.Where(id => !string.IsNullOrEmpty(id)));
        }

        // Add single ReceiverId if set (for backward compatibility - agent contact, etc.)
        if (!string.IsNullOrEmpty(model.ReceiverId) && !receiverIds.Contains(model.ReceiverId))
        {
            receiverIds.Add(model.ReceiverId);
        }

        if (!receiverIds.Any())
        {
            ModelState.AddModelError("", "Please select at least one recipient.");
            return View(model);
        }

        var recipients = new List<MessageParticipant>();
        foreach (var receiverId in receiverIds.Distinct())
        {
            var receiver = await _userManager.FindByIdAsync(receiverId);
            if (receiver == null) continue;

            recipients.Add(new MessageParticipant
            {
                Id = receiver.Id,
                Name = $"{receiver.FirstName} {receiver.LastName}",
                Email = receiver.Email ?? ""
            });
        }

        if (!recipients.Any())
        {
            ModelState.AddModelError("", "No valid recipients found.");
            return View(model);
        }

        var sender = new MessageParticipant { Id = user.Id, Name = $"{user.FirstName} {user.LastName}", Email = user.Email ?? "" };
        var sentCount = await _userMessageService.SendMessagesAsync(sender, recipients, model.Subject, model.Content, model.PropertyId);

        TempData["Success"] = sentCount == 1
            ? "Message sent successfully."
            : $"Message sent to {sentCount} recipients.";
        return RedirectToAction(nameof(Index), new { tab = "sent" });
    }

    // GET: User/Messages/SearchUsers - AJAX endpoint for user search
    [HttpGet]
    public async Task<IActionResult> SearchUsers(string query)
    {
        var currentUser = await _userManager.GetUserAsync(User);
        if (currentUser == null) return Json(new List<UserSearchResult>());

        if (string.IsNullOrWhiteSpace(query) || query.Length < 2)
        {
            return Json(new List<UserSearchResult>());
        }

        var users = await _userManager.Users
            .Where(u => u.Id != currentUser.Id && // Exclude current user
                (u.FirstName.Contains(query) ||
                 u.LastName.Contains(query) ||
                 (u.Email != null && u.Email.Contains(query))))
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .Take(10)
            .Select(u => new UserSearchResult
            {
                Id = u.Id,
                Name = (u.FirstName + " " + u.LastName).Trim(),
                Email = u.Email ?? "",
                Photo = u.ProfilePhoto
            })
            .ToListAsync();

        return Json(users);
    }

    // POST: User/Messages/Delete/5
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Home", new { area = "" });

        var deleted = await _userMessageService.SoftDeleteMessageAsync(id, user.Id, user.Email);

        if (!deleted)
        {
            TempData["Error"] = "flash.message.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.message.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }
}

public class UserComposeMessageViewModel
{
    public string? ReceiverId { get; set; }
    public string ReceiverName { get; set; } = string.Empty;
    public string ReceiverEmail { get; set; } = string.Empty;
    public List<string> ReceiverIds { get; set; } = new();
    public string Subject { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int? PropertyId { get; set; }
    public string? PropertyTitle { get; set; }
    public int? AgentId { get; set; }
}

public class UserSearchResult
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Photo { get; set; }
}
