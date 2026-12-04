using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Web.Controllers;
using BakkahHolding.Web.Models.Bookings;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>M8: "My bookings". Every read and write is scoped to the signed-in customer (no IDOR).</summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.Bookings)]
public class BookingsController : BookingControllerBase
{
    private readonly IBookingService _bookings;
    private readonly BookingQuoteService _quotes;
    private readonly ISiteSettings _settings;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public BookingsController(IBookingService bookings, BookingQuoteService quotes, ISiteSettings settings, IAuditLogService audit, ILocalizer l)
    {
        _bookings = bookings;
        _quotes = quotes;
        _settings = settings;
        _audit = audit;
        _l = l;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();
        return View(new BookingListViewModel { Bookings = await _bookings.ListForUserAsync(userId) });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();

        var booking = await _bookings.GetForUserAsync(id, userId);
        if (booking == null) return NotFound();

        var pay = (await _settings.GetAsync()).Payment;
        var now = DateTime.UtcNow;
        return View(new BookingDetailsViewModel
        {
            Booking = booking,
            Payments = await _quotes.PaymentsForBookingAsync(booking),
            Due = BookingRules.ComputeDue(booking, now),
            GatewayAvailable = pay.GatewayConfigured,
            BankTransferEnabled = pay.Bank.Enabled,
            GatewayCap = pay.MaxGatewayAmount,
            HoldExpired = BookingRules.IsHoldExpired(booking, now),
            CanCancel = booking.Status == BookingStatus.Pending && booking.PaidAmount <= 0
        });
    }

    /// <summary>Customers can cancel only while nothing has been paid; the property is released immediately.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();

        var result = await _bookings.CancelAsync(id, userId, isAdmin: false, reason: null);
        if (result.Success)
        {
            await _audit.LogAsync("booking.cancel", "Booking", id.ToString(), "Customer cancelled booking " + result.Booking?.ReferenceNo);
            TempData["Success"] = _l["booking.cancelled"];
        }
        else TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Details), new { id });
    }
}
