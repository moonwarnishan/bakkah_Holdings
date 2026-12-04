using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Rent;

/// <summary>
/// Applies settled Rent payments to invoices. Deliberately independent of <see cref="IPaymentService"/>
/// (which resolves the settlement handlers) so the dependency graph has no cycle.
/// PaidAmount is recomputed from Paid payments, so repeated notifications never double count.
/// </summary>
public sealed class RentSettlementService
{
    private readonly ApplicationDbContext _db;
    private readonly ISiteSettings _settings;

    public RentSettlementService(ApplicationDbContext db, ISiteSettings settings)
    {
        _db = db;
        _settings = settings;
    }

    /// <summary>
    /// Sets PaidAmount from the Paid payments of the invoice (plus the settlement being applied, in case the payments
    /// module notifies before its own save is visible). Idempotent by construction.
    /// </summary>
    public async Task RecomputePaidAsync(int invoiceId, PaymentSettlement? settlement, DateTime paidAt, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var invoice = await _db.RentInvoices.Include(i => i.Lease).FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
            if (invoice == null) return;

            var query = _db.Payments.Where(p => p.PurposeType == PaymentPurposeType.Rent && p.PurposeRefId == invoiceId
                                                 && p.Status == PaymentStatus.Paid);
            if (settlement != null) query = query.Where(p => p.Id != settlement.PaymentId);
            var paid = (await query.Select(p => p.Amount).ToListAsync(ct)).Sum();
            if (settlement is { Status: PaymentStatus.Paid }) paid += settlement.Amount;

            invoice.PaidAmount = Math.Round(paid, 2);
            var grace = invoice.Lease?.GraceDaysOverride ?? _settings.Current.Payment.GraceDays;
            RentInvoiceService.Reconcile(invoice, grace, paidAt);
            invoice.UpdatedAt = DateTime.UtcNow;
            try { await _db.SaveChangesAsync(ct); return; }
            catch (DbUpdateConcurrencyException)
            {
                _db.ChangeTracker.Clear(); // somebody else changed the invoice: re-read and recompute
            }
        }
        throw new InvalidOperationException("Could not apply the rent payment after several attempts.");
    }
}

/// <summary>Registered as <see cref="IPaymentSettlementHandler"/> for <see cref="PaymentPurposeType.Rent"/>.</summary>
public sealed class RentSettlementHandler : IPaymentSettlementHandler
{
    private readonly RentSettlementService _settlement;

    public RentSettlementHandler(RentSettlementService settlement) => _settlement = settlement;

    public PaymentPurposeType Purpose => PaymentPurposeType.Rent;

    public Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default)
    {
        if (settlement.Purpose != PaymentPurposeType.Rent) return Task.CompletedTask;
        // Paid and Refunded both trigger a recompute (a refunded payment simply stops counting).
        if (settlement.Status is not (PaymentStatus.Paid or PaymentStatus.Refunded)) return Task.CompletedTask;
        return _settlement.RecomputePaidAsync(settlement.PurposeRefId, settlement, DateTime.UtcNow, ct);
    }
}
