using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Payments;

/// <summary>Payment totals for dashboards. Read-only.</summary>
public sealed class ReportingService : IReportingService
{
    private readonly ApplicationDbContext _db;

    public ReportingService(ApplicationDbContext db) => _db = db;

    public async Task<PaymentSummary> GetPaymentSummaryAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var q = _db.Payments.AsNoTracking().AsQueryable();
        if (from.HasValue) { var f = BusinessTime.StartOfDayUtc(from.Value); q = q.Where(p => p.CreatedAt >= f); }
        if (to.HasValue) { var t = BusinessTime.EndOfDayUtcExclusive(to.Value); q = q.Where(p => p.CreatedAt < t); }

        var rows = await q.GroupBy(p => p.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Sum = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        decimal Sum(PaymentStatus s) => rows.Where(r => r.Status == s).Sum(r => r.Sum);
        int Count(PaymentStatus s) => rows.Where(r => r.Status == s).Sum(r => r.Count);

        var refunds = _db.PaymentRefunds.AsNoTracking().Where(r => r.Status == RefundStatus.Completed);
        if (from.HasValue) { var f = BusinessTime.StartOfDayUtc(from.Value); refunds = refunds.Where(r => r.CreatedAt >= f); }
        if (to.HasValue) { var t = BusinessTime.EndOfDayUtcExclusive(to.Value); refunds = refunds.Where(r => r.CreatedAt < t); }
        var refunded = (await refunds.Select(r => r.Amount).ToListAsync(ct)).Sum();

        return new PaymentSummary(
            TotalPaid: Sum(PaymentStatus.Paid), TotalPending: Sum(PaymentStatus.Pending), TotalRefunded: refunded,
            PaidCount: Count(PaymentStatus.Paid), PendingCount: Count(PaymentStatus.Pending),
            ReviewCount: Count(PaymentStatus.Review), FailedCount: Count(PaymentStatus.Failed));
    }

    public async Task<IReadOnlyList<RevenuePoint>> GetDailyRevenueAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        var f = from.Date;                          // business-day start (local date)
        var t = to.Date.AddDays(1);
        var fUtc = BusinessTime.StartOfDayUtc(f);
        var tUtc = BusinessTime.StartOfDayUtc(t);
        var rows = await _db.Payments.AsNoTracking()
            .Where(p => p.Status == PaymentStatus.Paid && p.PaidAt != null && p.PaidAt >= fUtc && p.PaidAt < tUtc)
            .Select(p => new { p.PaidAt, p.Amount })
            .ToListAsync(ct);
        var byDay = rows.GroupBy(r => BusinessTime.LocalDate(r.PaidAt!.Value)).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var points = new List<RevenuePoint>();
        for (var d = f; d < t; d = d.AddDays(1))
            points.Add(new RevenuePoint(d, byDay.TryGetValue(d, out var amt) ? amt : 0m));
        return points;
    }

    public async Task<IReadOnlyDictionary<PaymentPurposeType, decimal>> GetRevenueByPurposeAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var q = _db.Payments.AsNoTracking().Where(p => p.Status == PaymentStatus.Paid);
        if (from.HasValue) { var f = BusinessTime.StartOfDayUtc(from.Value); q = q.Where(p => p.PaidAt >= f); }
        if (to.HasValue) { var t = BusinessTime.EndOfDayUtcExclusive(to.Value); q = q.Where(p => p.PaidAt < t); }
        var rows = await q.GroupBy(p => p.PurposeType).Select(g => new { g.Key, Sum = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var result = Enum.GetValues<PaymentPurposeType>().ToDictionary(p => p, _ => 0m);
        foreach (var r in rows) result[r.Key] = r.Sum;
        return result;
    }

    public Task<int> CountOverdueInstallmentsAsync(CancellationToken ct = default) =>
        _db.Installments.AsNoTracking().CountAsync(i => i.Status == InstallmentStatus.Overdue, ct);

    public Task<int> CountOverdueRentInvoicesAsync(CancellationToken ct = default) =>
        _db.RentInvoices.AsNoTracking().CountAsync(i => i.Status == RentInvoiceStatus.Overdue, ct);
}
