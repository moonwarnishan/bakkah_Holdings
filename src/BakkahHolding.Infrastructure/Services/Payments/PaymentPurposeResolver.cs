using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.BookingInstallments;

namespace BakkahHolding.Infrastructure.Services.Payments;

/// <summary>
/// Tells the bank-transfer flow what a customer still owes for a booking, installment, rent invoice or service
/// request, and refuses anything the customer does not own (no IDOR).
/// </summary>
public sealed class PaymentPurposeResolver : IPaymentPurposeResolver
{
    private readonly ApplicationDbContext _db;

    public PaymentPurposeResolver(ApplicationDbContext db) => _db = db;

    public async Task<PurposeInfo> ResolveForUserAsync(PaymentPurposeType purpose, int refId, string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || refId <= 0) return PurposeInfo.NotFound;

        switch (purpose)
        {
            case PaymentPurposeType.Deposit:
            case PaymentPurposeType.Full:
            {
                var b = await _db.Bookings.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == refId && x.UserId == userId && !x.IsDeleted, ct);
                if (b == null || b.Status is BookingStatus.Cancelled or BookingStatus.Expired or BookingStatus.Completed)
                    return PurposeInfo.NotFound;
                // Installment bookings are paid line by line; Deposit/Full money would never be applied to them.
                if (b.PaymentMode == BookingPaymentMode.Installment) return PurposeInfo.NotFound;
                if (BookingRules.IsHoldExpired(b, DateTime.UtcNow)) return PurposeInfo.NotFound;
                var due = purpose == PaymentPurposeType.Deposit && b.DepositAmount > 0m
                    ? Math.Max(0m, Math.Min(b.DepositAmount, b.TotalPrice) - b.PaidAmount)
                    : b.OutstandingAmount;
                return new PurposeInfo(true, PaymentText.Money(due), b.Currency, b.ReferenceNo);
            }
            case PaymentPurposeType.Installment:
            {
                var i = await _db.Installments.AsNoTracking()
                    .Include(x => x.Plan).ThenInclude(p => p!.Booking)
                    .FirstOrDefaultAsync(x => x.Id == refId && !x.IsDeleted && x.Plan != null && x.Plan.Booking != null
                                              && x.Plan.Booking.UserId == userId, ct);
                if (i == null || i.Status is InstallmentStatus.Cancelled or InstallmentStatus.Paid) return PurposeInfo.NotFound;
                if (BookingRules.IsHoldExpired(i.Plan!.Booking!, DateTime.UtcNow)) return PurposeInfo.NotFound;
                // Same rule as PayInstallmentAsync: the down payment comes first.
                var earlier = i.Number > 0 && await _db.Installments.AsNoTracking().AnyAsync(x =>
                    x.InstallmentPlanId == i.InstallmentPlanId && !x.IsDeleted && x.Number == 0
                    && x.Status != InstallmentStatus.Paid && x.Status != InstallmentStatus.Cancelled, ct);
                if (earlier) return PurposeInfo.NotFound;
                return new PurposeInfo(true, PaymentText.Money(i.OutstandingAmount), i.Plan!.Currency,
                    $"{i.Plan.Booking!.ReferenceNo} #{i.Number}");
            }
            case PaymentPurposeType.Rent:
            {
                var r = await _db.RentInvoices.AsNoTracking()
                    .Include(x => x.Lease)
                    .FirstOrDefaultAsync(x => x.Id == refId && !x.IsDeleted && x.Lease != null && x.Lease.TenantUserId == userId, ct);
                if (r == null || r.Status is RentInvoiceStatus.Void or RentInvoiceStatus.Paid) return PurposeInfo.NotFound;
                return new PurposeInfo(true, PaymentText.Money(r.OutstandingAmount), r.Currency, r.InvoiceNo);
            }
            case PaymentPurposeType.Service:
            {
                var s = await _db.ServiceRequests.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == refId && x.UserId == userId && !x.IsDeleted, ct);
                if (s == null || s.IsPaid || s.Status is ServiceRequestStatus.Cancelled or ServiceRequestStatus.Rejected)
                    return PurposeInfo.NotFound;
                var paidSoFar = await _db.Payments.AsNoTracking()
                    .Where(p => p.PurposeType == PaymentPurposeType.Service && p.PurposeRefId == s.Id && p.Status == PaymentStatus.Paid)
                    .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
                var amount = Math.Max(0m, (s.QuotedAmount ?? 0m) - paidSoFar);
                if (amount <= 0m) return PurposeInfo.NotFound;
                return new PurposeInfo(true, PaymentText.Money(amount), s.Currency, s.ReferenceNo);
            }
            default:
                return PurposeInfo.NotFound;
        }
    }
}
