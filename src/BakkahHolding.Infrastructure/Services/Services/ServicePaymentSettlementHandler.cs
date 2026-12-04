using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.ServiceMarketplace;

/// <summary>
/// M6: called by IPaymentService after a payment with Purpose = Service changes to Paid (or Refunded).
/// Idempotent: the same settlement delivered twice (success redirect + IPN + reconciliation) changes nothing the second time.
/// </summary>
public sealed class ServicePaymentSettlementHandler : IPaymentSettlementHandler
{
    private readonly ApplicationDbContext _db;
    private readonly ServiceRequestNotifier _notifier;
    private readonly ILocalizer _l;

    public ServicePaymentSettlementHandler(ApplicationDbContext db, ServiceRequestNotifier notifier, ILocalizer localizer)
    {
        _db = db;
        _notifier = notifier;
        _l = localizer;
    }

    public PaymentPurposeType Purpose => PaymentPurposeType.Service;

    public async Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default)
    {
        if (settlement.Purpose != PaymentPurposeType.Service) return;

        var r = await _db.ServiceRequests.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == settlement.PurposeRefId, ct);
        if (r == null) return;

        if (settlement.Status == PaymentStatus.Paid)
        {
            await HandlePaidAsync(r, settlement, ct);
        }
        else if (settlement.Status == PaymentStatus.Refunded && r.IsPaid && r.PaymentId == settlement.PaymentId)
        {
            r.IsPaid = false;
            r.AdminNotes = Append(r.AdminNotes, _l.Get("services.note.refunded", settlement.TranId));
            await _db.SaveChangesAsync(ct);
        }
    }

    private async Task HandlePaidAsync(ServiceRequest r, PaymentSettlement s, CancellationToken ct)
    {
        if (r.IsPaid)
        {
            // Already settled. A different successful payment means the customer paid twice: flag it for the admin once.
            if (r.PaymentId != s.PaymentId && (r.AdminNotes == null || !r.AdminNotes.Contains(s.TranId, StringComparison.Ordinal)))
            {
                r.AdminNotes = Append(r.AdminNotes, _l.Get("services.note.duplicatePayment", s.TranId));
                await _db.SaveChangesAsync(ct);
            }
            return;
        }

        // Sum every Paid payment of the request (partial bank transfers, a re-quoted amount): the request is paid once
        // the total reaches the server-side quote, never on the strength of a single payment.
        var paidOthers = await _db.Payments.AsNoTracking()
            .Where(p => p.PurposeType == PaymentPurposeType.Service && p.PurposeRefId == r.Id && p.Status == PaymentStatus.Paid && p.Id != s.PaymentId)
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        var totalPaid = paidOthers + s.Amount;
        if (r.QuotedAmount is null || totalPaid < r.QuotedAmount.Value)
        {
            r.AdminNotes = Append(r.AdminNotes, _l.Get("services.note.amountMismatch", s.TranId));
            await _db.SaveChangesAsync(ct);
            return;
        }

        r.IsPaid = true;
        r.PaymentId = s.PaymentId;
        r.FinalAmount = totalPaid;
        if (r.Status is ServiceRequestStatus.New or ServiceRequestStatus.Quoted)
            r.Status = ServiceRequestStatus.Confirmed;
        if (r.Status is ServiceRequestStatus.Cancelled or ServiceRequestStatus.Rejected)
            r.AdminNotes = Append(r.AdminNotes, _l.Get("services.note.paidAfterClosed", s.TranId));
        await _db.SaveChangesAsync(ct);

        await _notifier.NotifyCustomerAsync(r, "services.notify.paid", NotificationType.Success, ct);
    }

    private static string Append(string? existing, string addition)
    {
        var line = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} {addition}";
        var combined = string.IsNullOrEmpty(existing) ? line : existing + "\n" + line;
        return combined.Length <= 2000 ? combined : combined[^2000..];
    }
}
