using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BakkahHolding.Infrastructure.Services.BookingInstallments;

/// <summary>
/// Single place that turns settled payments into booking / installment / property state. Everything is
/// recomputed from the Payment rows (not incremented), so the Deposit / Full / Installment settlement handlers
/// are idempotent: running the same settlement twice, or out of order, gives the same result.
/// </summary>
public sealed class BookingStateService
{
    private const int MaxAttempts = 4;
    private readonly ApplicationDbContext _db;
    private readonly ILogger<BookingStateService> _log;

    public BookingStateService(ApplicationDbContext db, ILogger<BookingStateService> log)
    {
        _db = db;
        _log = log;
    }

    // --------------------------------------------------------------------------------------------
    // Booking (Deposit / Full payments)
    // --------------------------------------------------------------------------------------------

    public async Task SyncBookingAsync(int bookingId, PaymentSettlement? current, CancellationToken ct = default)
    {
        var propertyId = 0;
        await RunWithRetryAsync(async () =>
        {
            var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct);
            if (booking == null) return;
            propertyId = booking.PropertyId;

            decimal paid;
            var linesSettled = true;
            if (booking.PaymentMode == BookingPaymentMode.Installment)
            {
                var rows = await _db.Installments.Where(i => i.InstallmentPlanId == booking.InstallmentPlanId)
                    .Select(i => new { i.PaidAmount, i.Amount, i.Status }).ToListAsync(ct);
                paid = rows.Sum(i => Math.Min(i.PaidAmount, i.Amount));
                linesSettled = rows.Where(i => i.Status != InstallmentStatus.Cancelled).All(i => i.Status == InstallmentStatus.Paid);
            }
            else
                paid = await PaidSumAsync(new[] { PaymentPurposeType.Deposit, PaymentPurposeType.Full }, booking.Id, current, ct);

            if (current != null && booking.PaymentMode != BookingPaymentMode.Installment && paid - booking.TotalPrice > BookingRules.Tolerance)
                await FlagOverpaymentAsync(current, paid - booking.TotalPrice, current.Purpose, booking.Id, ct);

            await ApplyBookingAsync(booking, paid, false, ct, linesSettled);
        }, ct);

        if (propertyId > 0) await RecomputePropertyStatusAsync(propertyId, ct);
    }

    // --------------------------------------------------------------------------------------------
    // Installment payments
    // --------------------------------------------------------------------------------------------

    public async Task SyncInstallmentAsync(int installmentId, PaymentSettlement? current, DateTime? paidAt, CancellationToken ct = default)
    {
        var propertyId = 0;
        await RunWithRetryAsync(async () =>
        {
            var inst = await _db.Installments.Include(i => i.Plan).FirstOrDefaultAsync(i => i.Id == installmentId, ct);
            if (inst?.Plan == null) return;

            var now = DateTime.UtcNow;
            var paid = await PaidSumAsync(new[] { PaymentPurposeType.Installment }, inst.Id, current, ct);
            inst.PaidAmount = paid;
            inst.UpdatedAt = now;
            var moneyOnClosedLine = false;

            if (inst.Status == InstallmentStatus.Cancelled)
            {
                moneyOnClosedLine = paid > 0;
            }
            else
            {
                var due = inst.Amount + inst.LateFee;
                if (paid > 0 && paid + BookingRules.Tolerance >= due)
                {
                    inst.Status = InstallmentStatus.Paid;
                    inst.PaidAt ??= paidAt ?? now;
                }
                else
                {
                    inst.PaidAt = null;
                    if (inst.Status == InstallmentStatus.Paid)
                        inst.Status = paid > 0 ? InstallmentStatus.PartiallyPaid : InstallmentStatus.Pending;
                    else if (paid > 0 && inst.Status == InstallmentStatus.Pending)
                        inst.Status = InstallmentStatus.PartiallyPaid;
                }
            }

            if (current != null && inst.Status != InstallmentStatus.Cancelled && paid - (inst.Amount + inst.LateFee) > BookingRules.Tolerance)
                await FlagOverpaymentAsync(current, paid - (inst.Amount + inst.LateFee), PaymentPurposeType.Installment, inst.Id, ct);

            var lines = await _db.Installments.Where(i => i.InstallmentPlanId == inst.InstallmentPlanId).ToListAsync(ct);
            // Late fees are income on top of the schedule: only principal counts toward the booking total.
            var totalPaid = lines.Where(i => i.Status != InstallmentStatus.Cancelled || i.PaidAmount > 0)
                .Sum(i => Math.Min(i.PaidAmount, i.Amount));
            var open = lines.Where(i => i.Status != InstallmentStatus.Cancelled).ToList();
            var plan = inst.Plan;
            if (open.Count > 0 && open.All(i => i.Status == InstallmentStatus.Paid))
            {
                if (plan.Status == InstallmentPlanStatus.Active) plan.Status = InstallmentPlanStatus.Completed;
            }
            else if (plan.Status == InstallmentPlanStatus.Completed)
            {
                plan.Status = InstallmentPlanStatus.Active;
            }
            plan.UpdatedAt = now;

            var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == plan.BookingId, ct);
            if (booking == null) return;
            propertyId = booking.PropertyId;
            await ApplyBookingAsync(booking, totalPaid, moneyOnClosedLine, ct, open.All(i => i.Status == InstallmentStatus.Paid));
        }, ct);

        if (propertyId > 0) await RecomputePropertyStatusAsync(propertyId, ct);
    }

    // --------------------------------------------------------------------------------------------
    // Property status (single source of truth for commerce status)
    // --------------------------------------------------------------------------------------------

    public async Task RecomputePropertyStatusAsync(int propertyId, CancellationToken ct = default)
    {
        await RunWithRetryAsync(async () =>
        {
            var property = await _db.Properties.FirstOrDefaultAsync(p => p.Id == propertyId, ct);
            if (property == null) return;

            var now = DateTime.UtcNow;
            var bookings = await _db.Bookings.AsNoTracking()
                .Where(b => b.PropertyId == propertyId && BookingRules.ActiveStatuses.Contains(b.Status))
                .Select(b => new { b.Status, b.ReservedUntil })
                .ToListAsync(ct);

            var sold = bookings.Any(b => b.Status == BookingStatus.Paid || b.Status == BookingStatus.Completed);
            var confirmed = bookings.Any(b => b.Status == BookingStatus.DepositPaid || b.Status == BookingStatus.PartiallyPaid);
            var holds = bookings.Where(b => b.Status == BookingStatus.Pending && b.ReservedUntil.HasValue && b.ReservedUntil.Value > now)
                .Select(b => b.ReservedUntil!.Value).ToList();
            var rented = await _db.Leases.AsNoTracking().AnyAsync(l => l.PropertyId == propertyId && l.Status == LeaseStatus.Active, ct);

            PropertyStatus target;
            DateTime? reservedUntil = null;
            if (sold) target = PropertyStatus.Sold;
            else if (rented) target = PropertyStatus.Rented;
            else if (confirmed || holds.Count > 0)
            {
                target = PropertyStatus.Reserved;
                if (!confirmed) reservedUntil = holds.Max();
            }
            else if (property.Status == PropertyStatus.Reserved || property.Status == PropertyStatus.Sold || property.Status == PropertyStatus.Rented)
                target = PropertyStatus.Available;
            else
                target = property.Status;

            if (property.Status != target || property.ReservedUntil != reservedUntil)
            {
                property.Status = target;
                property.ReservedUntil = reservedUntil;
                property.UpdatedAt = now;
            }
        }, ct);
    }

    // --------------------------------------------------------------------------------------------
    // Internals
    // --------------------------------------------------------------------------------------------

    /// <summary>Other Paid payments for the reference, plus the current settlement when it is Paid (order independent).</summary>
    private async Task<decimal> PaidSumAsync(PaymentPurposeType[] purposes, int refId, PaymentSettlement? current, CancellationToken ct)
    {
        var q = _db.Payments.AsNoTracking()
            .Where(p => purposes.Contains(p.PurposeType) && p.PurposeRefId == refId && p.Status == PaymentStatus.Paid);
        if (current != null)
        {
            var currentId = current.PaymentId;
            q = q.Where(p => p.Id != currentId);
        }
        var sum = await q.SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        if (current != null && current.Status == PaymentStatus.Paid) sum += current.Amount;
        return Math.Round(sum, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Records (once per payment) that more money was received than is owed, so an admin can refund or credit it.</summary>
    private async Task FlagOverpaymentAsync(PaymentSettlement current, decimal excess, PaymentPurposeType purpose, int refId, CancellationToken ct)
    {
        const string marker = "[OVERPAYMENT]";
        var paymentId = current.PaymentId;
        var flagged = await _db.PaymentLedgerEntries.AsNoTracking().AnyAsync(e =>
            e.PaymentId == paymentId && e.EntryType == LedgerEntryType.Adjustment && e.Note != null && e.Note.StartsWith(marker), ct);
        if (flagged) return;
        _db.PaymentLedgerEntries.Add(new PaymentLedgerEntry
        {
            PaymentId = paymentId,
            TranId = current.TranId,
            EntryType = LedgerEntryType.Adjustment,
            Direction = LedgerDirection.None,
            Amount = Math.Round(excess, 2, MidpointRounding.AwayFromZero),
            Currency = current.Currency,
            UserId = current.UserId,
            PurposeType = purpose,
            PurposeRefId = refId,
            Note = marker + " Received more than was due; excess needs admin attention."
        });
        _log.LogWarning("Overpayment detected on payment {PaymentId}.", paymentId);
    }

    private async Task ApplyBookingAsync(Booking booking, decimal paid, bool moneyOnClosedLine, CancellationToken ct, bool allLinesSettled = true)
    {
        var now = DateTime.UtcNow;
        booking.PaidAmount = paid;
        booking.UpdatedAt = now;

        if (booking.Status == BookingStatus.Completed) return;

        var computed = ComputeStatus(booking, paid);
        // An installment booking is only fully paid once every schedule line (including any late fee) is settled.
        if (computed == BookingStatus.Paid && !allLinesSettled) computed = BookingStatus.PartiallyPaid;

        if (booking.Status == BookingStatus.Cancelled || booking.Status == BookingStatus.Expired)
        {
            if (paid <= 0) return;

            var revivable = booking.Status == BookingStatus.Expired && await CanReviveAsync(booking, now, ct);
            if (revivable)
            {
                booking.Status = computed;
                booking.CancelledAt = null;
                booking.ConfirmedAt ??= now;
                booking.ReservedUntil = null;
                booking.AdminNotes = BookingRules.AppendNote(booking.AdminNotes, "Revived: payment received after the hold expired.");
                if (booking.InstallmentPlanId.HasValue) await ReviveInstallmentPlanAsync(booking.InstallmentPlanId.Value, ct);
            }
            else
            {
                var flagged = (booking.AdminNotes ?? string.Empty).Contains(BookingRules.PaidAfterCloseMarker, StringComparison.Ordinal);
                if (!flagged)
                    booking.AdminNotes = BookingRules.AppendNote(booking.AdminNotes, BookingRules.PaidAfterCloseMarker + " Payment received on a closed booking; handle manually.");
                _log.LogWarning("Payment received on closed booking {BookingId} ({Status}).", booking.Id, booking.Status);
            }
            return;
        }

        booking.Status = computed;
        if (computed != BookingStatus.Pending)
        {
            booking.ConfirmedAt ??= now;
            booking.ReservedUntil = null;
        }
    }

    private static BookingStatus ComputeStatus(Booking booking, decimal paid)
    {
        if (paid > 0 && paid + BookingRules.Tolerance >= booking.TotalPrice) return BookingStatus.Paid;
        if (paid <= 0) return BookingStatus.Pending;
        return Math.Abs(paid - booking.DepositAmount) <= BookingRules.Tolerance ? BookingStatus.DepositPaid : BookingStatus.PartiallyPaid;
    }

    private async Task<bool> CanReviveAsync(Booking booking, DateTime now, CancellationToken ct)
    {
        var property = await _db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == booking.PropertyId, ct);
        if (property == null || property.Status == PropertyStatus.Sold || property.Status == PropertyStatus.Rented) return false;
        var bookingId = booking.Id;
        var propertyId = booking.PropertyId;
        var blocked = await _db.Bookings.AsNoTracking().AnyAsync(o =>
            o.PropertyId == propertyId && o.Id != bookingId && BookingRules.ActiveStatuses.Contains(o.Status)
            && !(o.Status == BookingStatus.Pending && o.ReservedUntil <= now), ct);
        return !blocked;
    }

    private async Task ReviveInstallmentPlanAsync(int planId, CancellationToken ct)
    {
        var plan = await _db.InstallmentPlans.Include(p => p.Installments).FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan == null) return;
        plan.Status = InstallmentPlanStatus.Active;
        foreach (var line in plan.Installments.Where(i => i.Status == InstallmentStatus.Cancelled))
        {
            if (line.PaidAmount > 0 && line.PaidAmount + BookingRules.Tolerance >= line.Amount + line.LateFee)
                line.Status = InstallmentStatus.Paid;
            else
                line.Status = line.PaidAmount > 0 ? InstallmentStatus.PartiallyPaid : InstallmentStatus.Pending;
        }
    }

    /// <summary>Runs the work and saves; on a concurrency conflict reloads the conflicting rows and runs it again.</summary>
    private async Task RunWithRetryAsync(Func<Task> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await work();
                await _db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < MaxAttempts)
            {
                foreach (var entry in ex.Entries) await entry.ReloadAsync(ct);
            }
        }
    }
}
