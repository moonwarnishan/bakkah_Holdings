using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Payments;

/// <summary>Read and append access to the append-only payment ledger. Rows are never updated or deleted.</summary>
public sealed class PaymentLedgerService : IPaymentLedgerService
{
    private readonly ApplicationDbContext _db;

    public PaymentLedgerService(ApplicationDbContext db) => _db = db;

    public async Task AppendAsync(PaymentLedgerEntry entry, CancellationToken ct = default)
    {
        entry.Id = 0;
        entry.CreatedAt = DateTime.UtcNow;
        entry.Note = PaymentText.Trunc(entry.Note, 1000);
        _db.PaymentLedgerEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<PaymentLedgerEntry>> ForPaymentAsync(int paymentId, CancellationToken ct = default) =>
        await _db.PaymentLedgerEntries.AsNoTracking()
            .Where(e => e.PaymentId == paymentId).OrderBy(e => e.Id).ToListAsync(ct);

    public async Task<PagedList<PaymentLedgerEntry>> SearchAsync(
        DateTime? from, DateTime? to, LedgerEntryType? type, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var q = _db.PaymentLedgerEntries.AsNoTracking().AsQueryable();
        if (from.HasValue) { var f = BusinessTime.StartOfDayUtc(from.Value); q = q.Where(e => e.CreatedAt >= f); }
        if (to.HasValue) { var t = BusinessTime.EndOfDayUtcExclusive(to.Value); q = q.Where(e => e.CreatedAt < t); }
        if (type.HasValue) q = q.Where(e => e.EntryType == type.Value);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(e => e.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedList<PaymentLedgerEntry>(items, page, pageSize, total);
    }
}
