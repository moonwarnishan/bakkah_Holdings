using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Newsletter.View)]
public class SubscribersController : Controller
{
    private readonly INewsletterSubscriberService _subscriberService;
    private readonly IEmailService _emailService;
    private readonly ILogger<SubscribersController> _logger;

    public SubscribersController(
        INewsletterSubscriberService subscriberService,
        IEmailService emailService,
        ILogger<SubscribersController> logger)
    {
        _subscriberService = subscriberService;
        _emailService = emailService;
        _logger = logger;
    }

    public async Task<IActionResult> Index(string? search, string? status, int page = 1)
    {
        const int pageSize = 20;

        var result = await _subscriberService.GetSubscribersAsync(search, status, page, pageSize);

        ViewBag.Search = search;
        ViewBag.Status = status;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = result.TotalPages;
        ViewBag.TotalItems = result.TotalItems;
        ViewBag.TotalActive = result.TotalActive;
        ViewBag.TotalUnsubscribed = result.TotalUnsubscribed;

        return View(result.Subscribers);
    }

    [HasPermission(Permissions.Newsletter.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var subscriber = await _subscriberService.DeleteSubscriberAsync(id, User.Identity?.Name ?? "Admin");
        if (subscriber != null)
        {
            _logger.LogInformation("Subscriber {Email} deleted by {User}", subscriber.Email, User.Identity?.Name);
            TempData["Success"] = "flash.subscriber.deleted.successfully";
        }
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Newsletter.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var subscriber = await _subscriberService.ToggleStatusAsync(id);
        if (subscriber != null)
        {
            TempData["Success"] = subscriber.IsActive ? "flash.subscriber.activated" : "flash.subscriber.deactivated";
        }
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Newsletter.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSelected([FromBody] List<int> ids)
    {
        if (ids != null && ids.Count > 0)
        {
            var deletedBy = User.Identity?.Name ?? "Admin";
            var count = await _subscriberService.DeleteSelectedAsync(ids, deletedBy);

            _logger.LogInformation("{Count} subscribers deleted by {User}", count, User.Identity?.Name);
            return Json(new { success = true, message = $"{count} subscriber(s) deleted successfully." });
        }

        return Json(new { success = false, message = "No subscribers selected." });
    }

    [HasPermission(Permissions.Newsletter.Manage)]
    [HttpGet]
    public async Task<IActionResult> Export()
    {
        var subscribers = await _subscriberService.GetActiveSubscriberEmailsAsync();

        var csv = "Email\n" + string.Join("\n", subscribers);
        var bytes = System.Text.Encoding.UTF8.GetBytes(csv);

        return File(bytes, "text/csv", $"subscribers_{DateTime.Now:yyyyMMdd}.csv");
    }

    [HasPermission(Permissions.Newsletter.Manage)]
    public async Task<IActionResult> BulkEmail()
    {
        ViewBag.ActiveSubscribers = await _subscriberService.GetActiveSubscriberCountAsync();
        ViewBag.IsSmtpConfigured = await _emailService.IsSmtpConfiguredAsync();

        return View(new BulkEmailViewModel());
    }

    [HasPermission(Permissions.Newsletter.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendBulkEmail(BulkEmailViewModel model)
    {
        if (!await _emailService.IsSmtpConfiguredAsync())
        {
            TempData["Error"] = "flash.smtp.is.not.configured.please.configure.email.settings.first";
            return RedirectToAction(nameof(BulkEmail));
        }

        if (!ModelState.IsValid)
        {
            ViewBag.ActiveSubscribers = await _subscriberService.GetActiveSubscriberCountAsync();
            ViewBag.IsSmtpConfigured = true;
            return View("BulkEmail", model);
        }

        var activeCount = await _subscriberService.GetActiveSubscriberCountAsync();
        if (activeCount == 0)
        {
            TempData["Error"] = "flash.no.active.subscribers.found";
            return RedirectToAction(nameof(BulkEmail));
        }

        var result = await _subscriberService.SendBulkEmailAsync(model.Subject, model.Content);

        _logger.LogInformation("Bulk email sent by {User}: {Success} success, {Fail} failed",
            User.Identity?.Name, result.SuccessCount, result.FailCount);

        if (result.FailCount == 0)
        {
            TempData["Success"] = $"flash.email.sent|{result.SuccessCount}";
        }
        else
        {
            TempData["Warning"] = $"flash.email.partial|{result.SuccessCount}|{result.FailCount}";
        }

        return RedirectToAction(nameof(BulkEmail));
    }

    [HasPermission(Permissions.Newsletter.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendTestEmail(BulkEmailViewModel model, string testEmail)
    {
        if (!await _emailService.IsSmtpConfiguredAsync())
        {
            return Json(new { success = false, message = "SMTP is not configured." });
        }

        if (string.IsNullOrWhiteSpace(testEmail))
        {
            return Json(new { success = false, message = "Please enter a test email address." });
        }

        if (string.IsNullOrWhiteSpace(model.Subject) || string.IsNullOrWhiteSpace(model.Content))
        {
            return Json(new { success = false, message = "Please enter subject and content." });
        }

        var sent = await _subscriberService.SendTestEmailAsync(testEmail, model.Subject, model.Content);

        if (sent)
        {
            return Json(new { success = true, message = $"Test email sent to {testEmail}" });
        }

        return Json(new { success = false, message = "Failed to send test email. Please check SMTP settings." });
    }
}

public class BulkEmailViewModel
{
    public string Subject { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
}
