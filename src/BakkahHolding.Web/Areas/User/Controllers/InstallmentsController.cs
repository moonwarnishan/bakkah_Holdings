using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Web.Controllers;
using BakkahHolding.Web.Models.Bookings;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>M8: "My installments": schedule per booking and a "Pay now" per installment (new gateway session each time).</summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.Installments)]
public class InstallmentsController : BookingControllerBase
{
    private readonly IInstallmentService _installments;
    private readonly BookingQuoteService _quotes;
    private readonly ISiteSettings _settings;
    private readonly ILocalizer _l;

    public InstallmentsController(IInstallmentService installments, BookingQuoteService quotes, ISiteSettings settings, ILocalizer l)
    {
        _installments = installments;
        _quotes = quotes;
        _settings = settings;
        _l = l;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();
        return View(new PlanListViewModel { Plans = await _installments.ListPlansForUserAsync(userId) });
    }

    /// <summary>Schedule page. The id is the plan id.</summary>
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();

        var plan = await _installments.GetPlanForUserAsync(id, userId);
        if (plan?.Booking == null) return NotFound();

        var pay = (await _settings.GetAsync()).Payment;
        var booking = plan.Booking;
        booking.InstallmentPlan = plan;
        return View(new PlanDetailsViewModel
        {
            Plan = plan,
            Next = BookingRules.ComputeDue(booking, DateTime.UtcNow),
            Payments = await _quotes.PaymentsForBookingAsync(booking),
            GatewayAvailable = pay.GatewayConfigured,
            BankTransferEnabled = pay.Bank.Enabled,
            GatewayCap = pay.MaxGatewayAmount
        });
    }

    /// <summary>Pay now for one installment (the id is the installment id). Ownership is checked in the service.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int id)
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();

        var installment = await _installments.GetInstallmentForUserAsync(id, userId);
        if (installment == null) return NotFound();
        var planId = installment.InstallmentPlanId;

        var result = await _installments.PayInstallmentAsync(id, userId);
        var due = installment.OutstandingAmount > 0
            ? new BookingDue(PaymentPurposeType.Installment, installment.Id, Math.Round(installment.OutstandingAmount, 2, MidpointRounding.AwayFromZero))
            : null;
        var redirect = RedirectAfterPayment(result, due, await _settings.GetAsync());
        if (redirect != null) return redirect;

        TempData["Error"] = result.Error ?? _l["booking.error.paymentStart"];
        return RedirectToAction(nameof(Details), new { id = planId });
    }
}
