using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Web.Controllers;
using BakkahHolding.Web.Models.Bookings;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>M8 admin: installment plans and their schedule; overdue check and reminders on demand.</summary>
[Area(AppConstants.Areas.Admin)]
public class InstallmentsController : BookingControllerBase
{
    private readonly IInstallmentService _installments;
    private readonly BookingQuoteService _quotes;
    private readonly InstallmentReminderService _reminders;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public InstallmentsController(
        IInstallmentService installments, BookingQuoteService quotes, InstallmentReminderService reminders,
        IAuditLogService audit, ILocalizer l)
    {
        _installments = installments;
        _quotes = quotes;
        _reminders = reminders;
        _audit = audit;
        _l = l;
    }

    [HttpGet]
    [HasPermission(Permissions.Installments.View)]
    public async Task<IActionResult> Index(InstallmentPlanStatus? status, int page = 1)
    {
        var plans = await _installments.SearchPlansAsync(status, Math.Max(1, page), 20);
        return View(new AdminPlanListViewModel { Plans = plans, Status = status });
    }

    /// <summary>Plan details. The id is the plan id.</summary>
    [HttpGet]
    [HasPermission(Permissions.Installments.View)]
    public async Task<IActionResult> Details(int id)
    {
        var plan = await _quotes.GetPlanAsync(id);
        if (plan?.Booking == null) return NotFound();
        plan.Booking.InstallmentPlan = plan;
        return View(new PlanDetailsViewModel { Plan = plan, Payments = await _quotes.PaymentsForBookingAsync(plan.Booking) });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Installments.Manage)]
    public async Task<IActionResult> CancelPlan(int id)
    {
        try
        {
            await _installments.CancelPlanAsync(id, AdminId);
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        await _audit.LogAsync("installments.cancelPlan", "InstallmentPlan", id.ToString(), "Installment plan cancelled");
        TempData["Success"] = _l["booking.plan.cancelled"];
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Marks past-due installments overdue now (the background job does this every few minutes).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Installments.Manage)]
    public async Task<IActionResult> RunOverdueCheck()
    {
        var count = await _installments.MarkOverdueAsync(DateTime.UtcNow);
        await _audit.LogAsync("installments.markOverdue", "InstallmentPlan", null, "Overdue check run", new { count });
        TempData["Success"] = _l.Get("booking.admin.overdueMarked", count);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Emails a payment reminder for one installment (the id is the installment id).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Installments.Manage)]
    public async Task<IActionResult> Remind(int id, int planId)
    {
        var sent = await _reminders.SendReminderAsync(id);
        if (sent) await _audit.LogAsync("installments.remind", "Installment", id.ToString(), "Installment reminder sent");
        if (sent) TempData["Success"] = _l["booking.admin.reminderSent"];
        else TempData["Error"] = _l["booking.admin.reminderFailed"];
        return RedirectToAction(nameof(Details), new { id = planId });
    }
}
