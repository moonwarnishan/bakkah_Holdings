using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.BookingInstallments;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BakkahHolding.Infrastructure.Services.BookingInstallments;

public sealed class BookingService : IBookingService
{
    private readonly ApplicationDbContext _db;
    private readonly ISiteSettings _settings;
    private readonly IPaymentService _payments;
    private readonly IInstallmentService _installments;
    private readonly BookingStateService _state;
    private readonly ILocalizer _loc;
    private readonly ILogger<BookingService> _log;

    public BookingService(
        ApplicationDbContext db, ISiteSettings settings, IPaymentService payments, IInstallmentService installments,
        BookingStateService state, ILocalizer loc, ILogger<BookingService> log)
    {
        _db = db;
        _settings = settings;
        _payments = payments;
        _installments = installments;
        _state = state;
        _loc = loc;
        _log = log;
    }

    // --------------------------------------------------------------------------------------------
    // Create
    // --------------------------------------------------------------------------------------------

    public async Task<BookingResult> CreateAsync(CreateBookingRequest request, CancellationToken ct = default)
    {
        var name = request.ContactName?.Trim();
        var phone = BookingRules.NormalizeDigits(request.ContactPhone?.Trim());
        var email = request.ContactEmail?.Trim();
        var notes = request.Notes?.Trim();

        if (string.IsNullOrEmpty(name) || name.Length > 200) return BookingResult.Fail(_loc["booking.error.name"]);
        if (!BookingRules.IsValidPhone(phone)) return BookingResult.Fail(_loc["booking.error.phone"]);
        if (!string.IsNullOrEmpty(email) && !BookingRules.IsValidEmail(email)) return BookingResult.Fail(_loc["booking.error.email"]);
        if (notes != null && notes.Length > 1000) return BookingResult.Fail(_loc["booking.error.notes"]);
        if (!Enum.IsDefined(request.PaymentMode)) return BookingResult.Fail(_loc["booking.error.mode"]);
        if (string.IsNullOrEmpty(request.UserId) || !await _db.Users.AnyAsync(u => u.Id == request.UserId, ct))
            return BookingResult.Fail(_loc["booking.error.userNotFound"]);

        var now = DateTime.UtcNow;
        var userId = request.UserId;
        var openCount = await _db.Bookings.CountAsync(b => b.UserId == userId && b.Status == BookingStatus.Pending && b.ReservedUntil > now, ct);
        if (openCount >= BookingRules.MaxOpenPendingPerUser) return BookingResult.Fail(_loc.Get("booking.error.tooManyOpen", BookingRules.MaxOpenPendingPerUser));

        var property = await _db.Properties.Include(p => p.PropertyCategory).FirstOrDefaultAsync(p => p.Id == request.PropertyId, ct);
        if (property == null || !property.IsActive || !property.IsVerified || property.Status != PropertyStatus.Available)
            return BookingResult.Fail(_loc["booking.error.notAvailable"]);

        // Rent listings are leasable only; a direct POST must not buy or finance them.
        if (BakkahHolding.Domain.Common.ListingRules.IsRentListing(property)) return BookingResult.Fail(_loc["booking.reason.rentListing"]);

        var total = InstallmentCalculator.Round(property.Price);
        if (total <= 0) return BookingResult.Fail(_loc["booking.error.noPrice"]);

        var propertyId = property.Id;
        var blocked = await _db.Bookings.AnyAsync(b =>
            b.PropertyId == propertyId && BookingRules.ActiveStatuses.Contains(b.Status) && !(b.Status == BookingStatus.Pending && b.ReservedUntil <= now), ct);
        if (blocked) return BookingResult.Fail(_loc["booking.error.notAvailable"]);

        var settings = await _settings.GetAsync(ct);
        var pay = settings.Payment;
        var percent = Math.Clamp(pay.DepositPercent, 0m, 100m);
        var holdHours = pay.ReservationHoldHours > 0 ? pay.ReservationHoldHours : 24;
        var currency = NormalizeCurrency(property.CurrencyCode, settings.Currency.Code);

        decimal deposit;
        decimal usedPercent = 0m;
        int? tenure = null;
        decimal down = 0m;

        switch (request.PaymentMode)
        {
            case BookingPaymentMode.Full:
                deposit = total;
                break;

            case BookingPaymentMode.Deposit:
                if (percent <= 0) return BookingResult.Fail(_loc["booking.error.depositUnavailable"]);
                usedPercent = percent;
                deposit = InstallmentCalculator.PercentOf(total, percent);
                if (deposit <= 0) return BookingResult.Fail(_loc["booking.error.depositUnavailable"]);
                break;

            default:
                var tenures = _installments.AvailableTenures();
                if (tenures.Count == 0 || request.TenureMonths is not int t || !tenures.Contains(t))
                    return BookingResult.Fail(_loc["booking.error.tenure"]);
                tenure = t;
                usedPercent = percent;
                down = InstallmentCalculator.Round(request.DownPayment ?? 0m);
                var minDown = percent > 0 ? InstallmentCalculator.PercentOf(total, percent) : 0.01m;
                if (down < minDown || down >= total)
                    return BookingResult.Fail(_loc.Get("booking.error.downPayment", minDown.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), total.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
                deposit = down;
                break;
        }

        var booking = new Booking
        {
            ReferenceNo = await UniqueReferenceAsync(now, ct),
            PropertyId = property.Id,
            UserId = request.UserId,
            Status = BookingStatus.Pending,
            PaymentMode = request.PaymentMode,
            TotalPrice = total,
            DepositPercent = usedPercent,
            DepositAmount = deposit,
            PaidAmount = 0m,
            Currency = currency,
            ContactName = name,
            ContactPhone = phone,
            ContactEmail = string.IsNullOrEmpty(email) ? null : email,
            Notes = string.IsNullOrEmpty(notes) ? null : notes,
            ReservedUntil = now.AddHours(holdHours),
            CreatedAt = now
        };
        _db.Bookings.Add(booking);
        await _db.SaveChangesAsync(ct);

        // Lock-free tie-break: if another customer booked the same property at the same moment, the earlier booking id wins.
        var bookingId = booking.Id;
        var lostRace = await _db.Bookings.AnyAsync(b =>
            b.PropertyId == propertyId && b.Id < bookingId && BookingRules.ActiveStatuses.Contains(b.Status)
            && !(b.Status == BookingStatus.Pending && b.ReservedUntil <= now), ct);
        if (lostRace)
        {
            booking.Status = BookingStatus.Cancelled;
            booking.CancelledAt = DateTime.UtcNow;
            booking.AdminNotes = "Lost a simultaneous booking race.";
            await _db.SaveChangesAsync(ct);
            return BookingResult.Fail(_loc["booking.error.notAvailable"]);
        }

        if (request.PaymentMode == BookingPaymentMode.Installment && tenure.HasValue)
        {
            try
            {
                await _installments.CreatePlanAsync(new CreateInstallmentPlanRequest(booking.Id, tenure.Value, down, 0m, null), ct);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                _log.LogWarning(ex, "Installment plan creation failed for booking {BookingId}.", booking.Id);
                booking.Status = BookingStatus.Cancelled;
                booking.CancelledAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                await _state.RecomputePropertyStatusAsync(property.Id, ct);
                return BookingResult.Fail(_loc["booking.error.planFailed"]);
            }
        }

        await _state.RecomputePropertyStatusAsync(property.Id, ct);
        var created = await GetAsync(booking.Id, ct);
        return new BookingResult(true, created ?? booking, null);
    }

    // --------------------------------------------------------------------------------------------
    // Payment
    // --------------------------------------------------------------------------------------------

    public async Task<PaymentSessionResult> StartPaymentAsync(int bookingId, string userId, CancellationToken ct = default)
    {
        var booking = await _db.Bookings.AsNoTracking()
            .Include(b => b.Property).IgnoreQueryFilters()
            .Include(b => b.InstallmentPlan).ThenInclude(p => p!.Installments)
            .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserId == userId, ct);
        if (booking == null) return PaymentSessionResult.Fail(_loc["booking.error.notFound"]);

        var due = BookingRules.ComputeDue(booking, DateTime.UtcNow);
        if (due == null) return PaymentSessionResult.Fail(_loc["booking.error.nothingDue"]);

        if (due.Purpose == PaymentPurposeType.Installment)
            return await _installments.PayInstallmentAsync(due.RefId, userId, ct);

        var title = booking.Property?.Title ?? booking.ReferenceNo;
        var product = $"{title} ({booking.ReferenceNo})";
        if (product.Length > 100) product = product[..100];

        var request = new CreatePaymentRequest(
            due.Purpose, due.RefId, due.Amount, booking.Currency, userId,
            string.IsNullOrWhiteSpace(booking.ContactName) ? _loc["booking.customer"] : booking.ContactName!,
            booking.ContactEmail, booking.ContactPhone, product, "Real Estate",
            booking.Property?.Address, booking.Property?.City, booking.Property?.ZipCode);

        return await _payments.CreateSessionAsync(request, ct);
    }

    // --------------------------------------------------------------------------------------------
    // Reads
    // --------------------------------------------------------------------------------------------

    public Task<Booking?> GetAsync(int id, CancellationToken ct = default) =>
        _db.Bookings.AsNoTracking()
            .Include(b => b.Property).IgnoreQueryFilters()
            .Include(b => b.InstallmentPlan).ThenInclude(p => p!.Installments)
            .FirstOrDefaultAsync(b => b.Id == id, ct);

    public Task<Booking?> GetForUserAsync(int id, string userId, CancellationToken ct = default) =>
        _db.Bookings.AsNoTracking()
            .Include(b => b.Property).IgnoreQueryFilters()
            .Include(b => b.InstallmentPlan).ThenInclude(p => p!.Installments)
            .FirstOrDefaultAsync(b => b.Id == id && b.UserId == userId, ct);

    public async Task<IReadOnlyList<Booking>> ListForUserAsync(string userId, CancellationToken ct = default) =>
        await _db.Bookings.AsNoTracking()
            .Include(b => b.Property).IgnoreQueryFilters()
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(ct);

    public async Task<PagedList<Booking>> SearchAsync(BookingSearch search, CancellationToken ct = default)
    {
        var page = Math.Max(1, search.Page);
        var pageSize = Math.Clamp(search.PageSize, 1, 100);

        var q = _db.Bookings.AsNoTracking().Include(b => b.Property).IgnoreQueryFilters().AsQueryable();
        if (search.Status.HasValue) q = q.Where(b => b.Status == search.Status.Value);
        if (search.PropertyId.HasValue) q = q.Where(b => b.PropertyId == search.PropertyId.Value);
        if (!string.IsNullOrWhiteSpace(search.UserId)) q = q.Where(b => b.UserId == search.UserId);
        if (!string.IsNullOrWhiteSpace(search.Query))
        {
            var term = search.Query.Trim();
            q = q.Where(b => b.ReferenceNo.Contains(term)
                || (b.ContactName != null && b.ContactName.Contains(term))
                || (b.ContactPhone != null && b.ContactPhone.Contains(term))
                || (b.ContactEmail != null && b.ContactEmail.Contains(term))
                || (b.Property != null && b.Property.Title.Contains(term)));
        }

        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(b => b.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedList<Booking>(items, page, pageSize, total);
    }

    // --------------------------------------------------------------------------------------------
    // Cancel / complete / expire
    // --------------------------------------------------------------------------------------------

    public async Task<BookingResult> CancelAsync(int bookingId, string actorUserId, bool isAdmin, string? reason, CancellationToken ct = default)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct);
        if (booking == null || (!isAdmin && booking.UserId != actorUserId))
            return BookingResult.Fail(_loc["booking.error.notFound"]);

        if (booking.Status == BookingStatus.Completed) return BookingResult.Fail(_loc["booking.error.completedLocked"]);
        if (booking.Status is BookingStatus.Cancelled or BookingStatus.Expired) return BookingResult.Fail(_loc["booking.error.alreadyClosed"]);
        // Customers may only cancel unpaid bookings. Once money has been paid, an admin has to handle it.
        if (!isAdmin && (booking.PaidAmount > 0 || booking.Status != BookingStatus.Pending))
            return BookingResult.Fail(_loc["booking.error.contactToCancel"]);

        // A gateway session or bank transfer that is still being settled would land on a cancelled booking.
        if (!isAdmin)
        {
            var since = DateTime.UtcNow.AddMinutes(-Math.Max(5, (await _settings.GetAsync(ct)).Payment.PaymentExpiryMinutes));
            if (await HasInFlightPaymentAsync(booking, since, ct))
                return BookingResult.Fail(_loc["booking.error.paymentInFlight"]);
        }

        var now = DateTime.UtcNow;
        booking.Status = BookingStatus.Cancelled;
        booking.CancelledAt = now;
        booking.UpdatedAt = now;
        booking.ReservedUntil = null;
        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleanReason != null)
            booking.AdminNotes = BookingRules.AppendNote(booking.AdminNotes, (isAdmin ? "Cancelled by admin: " : "Cancelled by customer: ") + cleanReason);

        await CancelPlanLinesAsync(booking.Id, now, ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return BookingResult.Fail(_loc["booking.error.conflict"]);
        }

        await _state.RecomputePropertyStatusAsync(booking.PropertyId, ct);
        return new BookingResult(true, booking, null);
    }

    public async Task<BookingResult> CompleteAsync(int bookingId, string adminUserId, CancellationToken ct = default)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct);
        if (booking == null) return BookingResult.Fail(_loc["booking.error.notFound"]);
        if (booking.Status == BookingStatus.Completed) return new BookingResult(true, booking, null);
        if (booking.Status != BookingStatus.Paid || booking.PaidAmount + BookingRules.Tolerance < booking.TotalPrice)
            return BookingResult.Fail(_loc["booking.error.notFullyPaid"]);

        booking.Status = BookingStatus.Completed;
        booking.UpdatedAt = DateTime.UtcNow;
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return BookingResult.Fail(_loc["booking.error.conflict"]);
        }

        await _state.RecomputePropertyStatusAsync(booking.PropertyId, ct);
        return new BookingResult(true, booking, null);
    }

    public async Task<int> ExpireStaleAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var payWindow = now.AddMinutes(-Math.Max(5, (await _settings.GetAsync(ct)).Payment.PaymentExpiryMinutes));

        var stale = await _db.Bookings
            .Where(b => b.Status == BookingStatus.Pending && b.ReservedUntil != null && b.ReservedUntil <= now)
            .OrderBy(b => b.ReservedUntil)
            .Take(200)
            .ToListAsync(ct);

        var expired = 0;
        var touchedProperties = new HashSet<int>();
        foreach (var booking in stale)
        {
            if (await HasInFlightPaymentAsync(booking, payWindow, ct)) continue;

            booking.Status = BookingStatus.Expired;
            booking.CancelledAt = now;
            booking.UpdatedAt = now;
            await CancelPlanLinesAsync(booking.Id, now, ct);
            touchedProperties.Add(booking.PropertyId);
            expired++;
        }

        if (expired == 0) return 0;

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // A payment settled while we were expiring. Reload and let the next run decide.
            foreach (var entry in ex.Entries) await entry.ReloadAsync(ct);
            _log.LogInformation("Booking expiry skipped a conflicting row; will retry next run.");
            return 0;
        }

        foreach (var propertyId in touchedProperties) await _state.RecomputePropertyStatusAsync(propertyId, ct);
        return expired;
    }

    public Task RecomputePropertyStatusAsync(int propertyId, CancellationToken ct = default) =>
        _state.RecomputePropertyStatusAsync(propertyId, ct);

    // --------------------------------------------------------------------------------------------
    // Helpers
    // --------------------------------------------------------------------------------------------

    private async Task<bool> HasInFlightPaymentAsync(Booking booking, DateTime since, CancellationToken ct)
    {
        var bookingId = booking.Id;
        var direct = await _db.Payments.AsNoTracking().AnyAsync(p =>
            (p.Status == PaymentStatus.Review || (p.Status == PaymentStatus.Pending && (p.CreatedAt >= since || p.Method == PaymentMethod.BankTransfer)))
            && (p.PurposeType == PaymentPurposeType.Deposit || p.PurposeType == PaymentPurposeType.Full)
            && p.PurposeRefId == bookingId, ct);
        if (direct) return true;
        if (!booking.InstallmentPlanId.HasValue) return false;

        var planId = booking.InstallmentPlanId.Value;
        var lineIds = await _db.Installments.AsNoTracking().Where(i => i.InstallmentPlanId == planId).Select(i => i.Id).ToListAsync(ct);
        if (lineIds.Count == 0) return false;
        return await _db.Payments.AsNoTracking().AnyAsync(p =>
            (p.Status == PaymentStatus.Review || (p.Status == PaymentStatus.Pending && (p.CreatedAt >= since || p.Method == PaymentMethod.BankTransfer)))
            && p.PurposeType == PaymentPurposeType.Installment && lineIds.Contains(p.PurposeRefId), ct);
    }

    private async Task CancelPlanLinesAsync(int bookingId, DateTime now, CancellationToken ct)
    {
        var plans = await _db.InstallmentPlans.Include(p => p.Installments).Where(p => p.BookingId == bookingId).ToListAsync(ct);
        foreach (var plan in plans)
        {
            if (plan.Status == InstallmentPlanStatus.Active) plan.Status = InstallmentPlanStatus.Cancelled;
            plan.UpdatedAt = now;
            foreach (var line in plan.Installments.Where(i => i.Status != InstallmentStatus.Paid && i.Status != InstallmentStatus.Cancelled))
            {
                line.Status = InstallmentStatus.Cancelled;
                line.UpdatedAt = now;
            }
        }
    }

    private async Task<string> UniqueReferenceAsync(DateTime now, CancellationToken ct)
    {
        for (var i = 0; i < 5; i++)
        {
            var reference = BookingRules.NewReferenceNo(now);
            if (!await _db.Bookings.AnyAsync(b => b.ReferenceNo == reference, ct)) return reference;
        }
        return BookingRules.NewReferenceNo(now) + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
    }

    private static string NormalizeCurrency(string? propertyCurrency, string siteCurrency)
    {
        var code = !string.IsNullOrWhiteSpace(propertyCurrency) ? propertyCurrency : siteCurrency;
        code = (code ?? "BDT").Trim().ToUpperInvariant();
        return code.Length == 3 ? code : "BDT";
    }
}
