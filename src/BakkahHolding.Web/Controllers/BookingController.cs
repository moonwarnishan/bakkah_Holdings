using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Web.Models.Bookings;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Leads.Capture;

namespace BakkahHolding.Web.Controllers;

/// <summary>
/// M8 public booking flow: "Book now" on a property -> Booking (Pending, hold) -> pay through IPaymentService.
/// Signed-in customers only. The amount to pay always comes from the server; a customer can only act on their own booking.
/// </summary>
[HasPermission(Permissions.Customer.Bookings)]
public class BookingController : BookingControllerBase
{
    private readonly IBookingService _bookings;
    private readonly BookingQuoteService _quotes;
    private readonly ISiteSettings _settings;
    private readonly IMoneyFormatter _money;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ILocalizer _l;
    private readonly ILeadCaptureService _leadCapture;

    public BookingController(
        IBookingService bookings, BookingQuoteService quotes, ISiteSettings settings, IMoneyFormatter money,
        UserManager<ApplicationUser> users, ILocalizer l, ILeadCaptureService leadCapture)
    {
        _bookings = bookings;
        _quotes = quotes;
        _settings = settings;
        _money = money;
        _users = users;
        _l = l;
        _leadCapture = leadCapture;
    }

    [HttpGet("booking/new")]
    public async Task<IActionResult> Create(int propertyId)
    {
        var quote = await _quotes.GetQuoteAsync(propertyId);
        if (quote == null) return NotFound();

        var user = await _users.GetUserAsync(User);
        var form = new BookingFormModel
        {
            PropertyId = propertyId,
            ContactName = user == null ? null : $"{user.FirstName} {user.LastName}".Trim(),
            ContactPhone = user?.PhoneNumber,
            ContactEmail = user?.Email,
            Quote = quote
        };
        return View(form);
    }

    [HttpPost("booking/new"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(BookingFormModel form)
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();

        var quote = await _quotes.GetQuoteAsync(form.PropertyId);
        if (quote == null) return NotFound();
        form.Quote = quote;

        if (!ModelState.IsValid)
        {
            // Binding errors (e.g. a tampered enum) come in English from the framework; show a localized message instead.
            ModelState.Clear();
            ModelState.AddModelError(string.Empty, _l["booking.error.generic"]);
            return View(form);
        }

        decimal? down = null;
        if (form.PaymentMode == BookingPaymentMode.Installment)
        {
            var raw = BookingRules.NormalizeDigits(form.DownPayment).Replace(",", string.Empty).Trim();
            if (raw.Length == 0) down = 0m;
            else if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) down = parsed;
            else
            {
                ModelState.AddModelError(nameof(form.DownPayment), _l["booking.error.downPaymentInvalid"]);
                return View(form);
            }
        }

        var result = await _bookings.CreateAsync(new CreateBookingRequest(
            form.PropertyId, userId, form.PaymentMode,
            form.ContactName ?? string.Empty, form.ContactPhone ?? string.Empty, form.ContactEmail, form.Notes,
            form.PaymentMode == BookingPaymentMode.Installment ? form.TenureMonths : null, down));

        if (!result.Success || result.Booking == null)
        {
            ModelState.AddModelError(string.Empty, result.Error ?? _l["booking.error.generic"]);
            return View(form);
        }

        var booking = result.Booking;

        // The customer who starts a booking is a lead too (merged into their open lead when they already enquired). Never blocks the booking.
        await _leadCapture.CaptureAsync(HttpContext, new LeadCaptureInput
        {
            SourceCode = LeadSourceCodes.WebsiteBooking,
            FormKey = "booking-start",
            Name = form.ContactName,
            Phone = form.ContactPhone,
            Email = form.ContactEmail,
            Message = form.Notes,
            PropertyId = form.PropertyId,
            UserId = userId
        }, HttpContext.RequestAborted);

        var site = await _settings.GetAsync();
        var payment = await _bookings.StartPaymentAsync(booking.Id, userId);
        var redirect = RedirectAfterPayment(payment, BookingRules.ComputeDue(booking, DateTime.UtcNow), site);
        if (redirect != null) return redirect;

        TempData["Error"] = payment.Error ?? _l["booking.error.paymentStart"];
        return RedirectToAction("Details", "Bookings", new { area = AppConstants.Areas.User, id = booking.Id });
    }

    /// <summary>/booking/{id}: owner only; the detail page lives in the customer dashboard.</summary>
    [HttpGet("booking/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();
        var booking = await _bookings.GetForUserAsync(id, userId);
        if (booking == null) return NotFound();
        return RedirectToAction("Details", "Bookings", new { area = AppConstants.Areas.User, id });
    }

    /// <summary>Pay now: starts a new gateway session for what is due (deposit, balance, or the next installment).</summary>
    [HttpPost("booking/{id:int}/pay"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int id)
    {
        var userId = CurrentUserId;
        if (userId == null) return Challenge();

        var booking = await _bookings.GetForUserAsync(id, userId);
        if (booking == null) return NotFound();

        var due = BookingRules.ComputeDue(booking, DateTime.UtcNow);
        var result = await _bookings.StartPaymentAsync(id, userId);
        var redirect = RedirectAfterPayment(result, due, await _settings.GetAsync());
        if (redirect != null) return redirect;

        TempData["Error"] = result.Error ?? _l["booking.error.paymentStart"];
        return RedirectToAction("Details", "Bookings", new { area = AppConstants.Areas.User, id });
    }

    /// <summary>Live installment schedule for the booking form (read-only, no data is stored).</summary>
    [HttpGet("booking/preview")]
    public async Task<IActionResult> Preview(int propertyId, int tenure, string? down)
    {
        var quote = await _quotes.GetQuoteAsync(propertyId);
        if (quote == null) return NotFound();

        var raw = BookingRules.NormalizeDigits(down).Replace(",", string.Empty).Trim();
        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var downAmount))
            return Json(new { ok = false, message = _l["booking.error.downPaymentInvalid"] });

        var preview = _quotes.Preview(quote, tenure, downAmount);
        if (preview == null)
            return Json(new
            {
                ok = false,
                message = _l.Get("booking.error.downPayment", _money.Format(quote.MinDownPayment, _l.Language, quote.Currency), _money.Format(quote.Price, _l.Language, quote.Currency))
            });

        var culture = CultureInfo.GetCultureInfo(_l.Language);
        return Json(new
        {
            ok = true,
            financed = _money.Format(preview.FinancedAmount, _l.Language, quote.Currency),
            interest = _money.Format(preview.InterestAmount, _l.Language, quote.Currency),
            lines = preview.Lines.Select(x => new
            {
                number = x.Number.ToString(culture),
                due = x.DueDate.ToString("d", culture),
                amount = _money.Format(x.Amount, _l.Language, quote.Currency)
            })
        });
    }
}
