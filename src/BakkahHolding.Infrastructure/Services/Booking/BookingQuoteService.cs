using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.BookingInstallments;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BakkahHolding.Infrastructure.Services.BookingInstallments;

/// <summary>Everything the booking page / property panel needs about one property (amounts come from settings).</summary>
public sealed record BookingQuote(
    int PropertyId, string Title, string? TitleBn, string? Slug, string? Image, string? City,
    PropertyStatus Status, bool Bookable, string? UnavailableReasonKey,
    decimal Price, string Currency,
    bool DepositAvailable, decimal DepositPercent, decimal DepositAmount,
    IReadOnlyList<int> Tenures, decimal MinDownPayment,
    int HoldHours, decimal GatewayCap, bool GatewayConfigured, bool BankEnabled);

public sealed record BookingPaymentRow(
    int Id, string TranId, PaymentPurposeType Purpose, int RefId, decimal Amount, string Currency,
    PaymentStatus Status, PaymentMethod Method, DateTime CreatedAt, DateTime? PaidAt);

/// <summary>Read-only helper behind the booking panel, the booking form and the live installment preview.</summary>
public sealed class BookingQuoteService
{
    private readonly ApplicationDbContext _db;
    private readonly ISiteSettings _settings;
    private readonly IInstallmentService _installments;

    public BookingQuoteService(ApplicationDbContext db, ISiteSettings settings, IInstallmentService installments)
    {
        _db = db;
        _settings = settings;
        _installments = installments;
    }

    public async Task<BookingQuote?> GetQuoteAsync(int propertyId, CancellationToken ct = default)
    {
        var p = await _db.Properties.AsNoTracking().Include(x => x.PropertyCategory).FirstOrDefaultAsync(x => x.Id == propertyId, ct);
        if (p == null || !p.IsActive || !p.IsVerified) return null;

        var settings = await _settings.GetAsync(ct);
        var pay = settings.Payment;
        var price = InstallmentCalculator.Round(p.Price);
        var percent = Math.Clamp(pay.DepositPercent, 0m, 100m);
        var code = string.IsNullOrWhiteSpace(p.CurrencyCode) ? settings.Currency.Code : p.CurrencyCode!.Trim().ToUpperInvariant();

        var now = DateTime.UtcNow;
        string? reason = null;
        if (BakkahHolding.Domain.Common.ListingRules.IsRentListing(p)) reason = "booking.reason.rentListing";
        else if (price <= 0) reason = "booking.reason.noPrice";
        else if (p.Status != PropertyStatus.Available) reason = "booking.reason." + p.Status.ToString().ToLowerInvariant();
        else
        {
            var blocked = await _db.Bookings.AsNoTracking().AnyAsync(b =>
                b.PropertyId == propertyId && BookingRules.ActiveStatuses.Contains(b.Status)
                && !(b.Status == BookingStatus.Pending && b.ReservedUntil <= now), ct);
            if (blocked) reason = "booking.reason.reserved";
        }

        var deposit = percent > 0 && price > 0 ? InstallmentCalculator.PercentOf(price, percent) : 0m;
        var tenures = price > 0 ? _installments.AvailableTenures() : Array.Empty<int>();
        var minDown = percent > 0 ? deposit : 0.01m;

        return new BookingQuote(
            p.Id, p.Title, p.TitleBn, p.Slug, p.FeaturedImage, p.City, p.Status, reason == null, reason,
            price, code, percent > 0 && deposit > 0, percent, deposit, tenures, minDown,
            pay.ReservationHoldHours > 0 ? pay.ReservationHoldHours : 24,
            pay.MaxGatewayAmount, pay.GatewayConfigured, pay.Bank.Enabled);
    }

    /// <summary>Admin read of a plan by id (no ownership filter: only call from permission-protected admin actions).</summary>
    public Task<InstallmentPlan?> GetPlanAsync(int planId, CancellationToken ct = default) =>
        _db.InstallmentPlans.AsNoTracking()
            .Include(p => p.Installments)
            .Include(p => p.Booking).ThenInclude(b => b!.Property).IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == planId, ct);

    /// <summary>Payment attempts for a booking (deposit / full / its installments), newest first. Caller checks ownership first.</summary>
    public async Task<IReadOnlyList<BookingPaymentRow>> PaymentsForBookingAsync(Booking booking, CancellationToken ct = default)
    {
        var bookingId = booking.Id;
        var lineIds = booking.InstallmentPlan?.Installments.Select(i => i.Id).ToList() ?? new List<int>();
        return await _db.Payments.AsNoTracking()
            .Where(p => ((p.PurposeType == PaymentPurposeType.Deposit || p.PurposeType == PaymentPurposeType.Full) && p.PurposeRefId == bookingId)
                || (p.PurposeType == PaymentPurposeType.Installment && lineIds.Contains(p.PurposeRefId)))
            .OrderByDescending(p => p.CreatedAt)
            .Take(100)
            .Select(p => new BookingPaymentRow(p.Id, p.TranId, p.PurposeType, p.PurposeRefId, p.Amount, p.Currency, p.Status, p.Method, p.CreatedAt, p.PaidAt))
            .ToListAsync(ct);
    }

    /// <summary>Null when the inputs do not make a valid schedule.</summary>
    public InstallmentPreview? Preview(BookingQuote quote, int tenureMonths, decimal downPayment)
    {
        if (!quote.Tenures.Contains(tenureMonths)) return null;
        var down = InstallmentCalculator.Round(downPayment);
        if (down < quote.MinDownPayment || down >= quote.Price) return null;
        return InstallmentCalculator.Preview(quote.Price, down, tenureMonths, 0m, DateTime.UtcNow.AddMonths(1));
    }
}
