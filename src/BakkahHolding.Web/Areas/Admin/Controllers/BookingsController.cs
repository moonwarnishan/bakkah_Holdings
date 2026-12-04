using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Web.Controllers;
using BakkahHolding.Web.Models.Bookings;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>M8 admin: bookings list, details, cancel and complete (sale completed => property Sold).</summary>
[Area(AppConstants.Areas.Admin)]
public class BookingsController : BookingControllerBase
{
    private readonly IBookingService _bookings;
    private readonly BookingQuoteService _quotes;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public BookingsController(IBookingService bookings, BookingQuoteService quotes, IAuditLogService audit, ILocalizer l)
    {
        _bookings = bookings;
        _quotes = quotes;
        _audit = audit;
        _l = l;
    }

    [HttpGet]
    [HasPermission(Permissions.Bookings.View)]
    public async Task<IActionResult> Index(BookingStatus? status, string? q, int page = 1)
    {
        var result = await _bookings.SearchAsync(new BookingSearch(Status: status, Query: q, Page: Math.Max(1, page), PageSize: 20));
        return View(new AdminBookingListViewModel { Bookings = result, Status = status, Query = q });
    }

    [HttpGet]
    [HasPermission(Permissions.Bookings.View)]
    public async Task<IActionResult> Details(int id)
    {
        var booking = await _bookings.GetAsync(id);
        if (booking == null) return NotFound();
        return View(new AdminBookingDetailsViewModel { Booking = booking, Payments = await _quotes.PaymentsForBookingAsync(booking) });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Bookings.Manage)]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var result = await _bookings.CancelAsync(id, AdminId, isAdmin: true, reason);
        if (result.Success)
        {
            await _audit.LogAsync("booking.cancel", "Booking", id.ToString(), "Admin cancelled booking " + result.Booking?.ReferenceNo,
                new { reason });
            TempData["Success"] = _l["booking.cancelled"];
            if (result.Booking is { PaidAmount: > 0 }) TempData["Success"] = _l["booking.cancelledPaidNote"];
        }
        else TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Bookings.Manage)]
    public async Task<IActionResult> Complete(int id)
    {
        var result = await _bookings.CompleteAsync(id, AdminId);
        if (result.Success)
        {
            await _audit.LogAsync("booking.complete", "Booking", id.ToString(), "Sale completed for booking " + result.Booking?.ReferenceNo);
            TempData["Success"] = _l["booking.completed"];
        }
        else TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Details), new { id });
    }
}
