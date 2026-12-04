using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Rent;

public sealed class LeaseService : ILeaseService
{
    private readonly ApplicationDbContext _db;
    private readonly IBookingService _booking;
    private readonly ISiteSettings _settings;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public LeaseService(ApplicationDbContext db, IBookingService booking, ISiteSettings settings, IAuditLogService audit, ILocalizer l)
    {
        _db = db;
        _booking = booking;
        _settings = settings;
        _audit = audit;
        _l = l;
    }

    // ------------------------------------------------------------------ validation

    private async Task<string?> ValidateAsync(CreateLeaseRequest r, int? ignoreLeaseId, CancellationToken ct)
    {
        if (r.MonthlyRent <= 0 || r.MonthlyRent > 999_999_999m) return _l["rent.error.rentInvalid"];
        if (r.SecurityDeposit < 0 || r.SecurityDeposit > 999_999_999m) return _l["rent.error.depositInvalid"];
        if (r.DueDay < 1 || r.DueDay > 28) return _l["rent.error.dueDayInvalid"];
        if (r.EndDate.HasValue && r.EndDate.Value.Date < r.StartDate.Date) return _l["rent.error.endBeforeStart"];
        if (r.GraceDaysOverride is < 0 or > 365) return _l["rent.error.graceInvalid"];
        if (r.LateFeeFixedOverride is < 0 or > 999_999_999m) return _l["rent.error.lateFeeInvalid"];
        if (r.LateFeePercentOverride is < 0 or > 100) return _l["rent.error.lateFeeInvalid"];
        if (r.Notes is { Length: > 1000 }) return _l["rent.error.notesTooLong"];

        if (string.IsNullOrWhiteSpace(r.TenantUserId) || !await _db.Users.AnyAsync(u => u.Id == r.TenantUserId && u.IsActive, ct))
            return _l["rent.error.tenantNotFound"];

        var property = await _db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.PropertyId, ct);
        if (property == null) return _l["rent.error.propertyNotFound"];
        return await PropertyConflictAsync(property, ignoreLeaseId, ct);
    }

    /// <summary>A property can host a new or activated lease only when nothing else holds it.</summary>
    private async Task<string?> PropertyConflictAsync(Property property, int? ignoreLeaseId, CancellationToken ct)
    {
        if (property.Status is PropertyStatus.Sold or PropertyStatus.Reserved or PropertyStatus.Pending)
            return _l["rent.error.propertyUnavailable"];
        var hasActive = await _db.Leases.AnyAsync(l => l.PropertyId == property.Id && l.Status == LeaseStatus.Active
                                                       && (ignoreLeaseId == null || l.Id != ignoreLeaseId), ct);
        return hasActive ? _l["rent.error.propertyHasActiveLease"] : null;
    }

    // ------------------------------------------------------------------ commands

    public async Task<LeaseResult> CreateAsync(CreateLeaseRequest request, CancellationToken ct = default)
    {
        var error = await ValidateAsync(request, null, ct);
        if (error != null) return LeaseResult.Fail(error);

        var lease = new Lease
        {
            PropertyId = request.PropertyId,
            TenantUserId = request.TenantUserId,
            StartDate = request.StartDate.Date,
            EndDate = request.EndDate?.Date,
            MonthlyRent = Math.Round(request.MonthlyRent, 2),
            SecurityDeposit = Math.Round(request.SecurityDeposit, 2),
            Currency = (await _settings.GetAsync(ct)).Currency.Code,
            DueDay = request.DueDay,
            GraceDaysOverride = request.GraceDaysOverride,
            LateFeeFixedOverride = request.LateFeeFixedOverride,
            LateFeePercentOverride = request.LateFeePercentOverride,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            Status = LeaseStatus.Draft
        };
        _db.Leases.Add(lease);
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("Create", nameof(Lease), lease.Id.ToString(), $"Lease #{lease.Id} created (property {lease.PropertyId}).");
        return new LeaseResult(true, lease, null);
    }

    public async Task<LeaseResult> UpdateAsync(int leaseId, CreateLeaseRequest request, CancellationToken ct = default)
    {
        var lease = await _db.Leases.FirstOrDefaultAsync(l => l.Id == leaseId, ct);
        if (lease == null) return LeaseResult.Fail(_l["rent.error.leaseNotFound"]);
        if (lease.Status != LeaseStatus.Draft) return LeaseResult.Fail(_l["rent.error.leaseNotDraft"]);

        var error = await ValidateAsync(request, leaseId, ct);
        if (error != null) return LeaseResult.Fail(error);

        lease.PropertyId = request.PropertyId;
        lease.TenantUserId = request.TenantUserId;
        lease.StartDate = request.StartDate.Date;
        lease.EndDate = request.EndDate?.Date;
        lease.MonthlyRent = Math.Round(request.MonthlyRent, 2);
        lease.SecurityDeposit = Math.Round(request.SecurityDeposit, 2);
        lease.DueDay = request.DueDay;
        lease.GraceDaysOverride = request.GraceDaysOverride;
        lease.LateFeeFixedOverride = request.LateFeeFixedOverride;
        lease.LateFeePercentOverride = request.LateFeePercentOverride;
        lease.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        lease.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("Update", nameof(Lease), lease.Id.ToString(), $"Lease #{lease.Id} updated.");
        return new LeaseResult(true, lease, null);
    }

    public async Task<LeaseResult> ActivateAsync(int leaseId, string adminUserId, CancellationToken ct = default)
    {
        var lease = await _db.Leases.FirstOrDefaultAsync(l => l.Id == leaseId, ct);
        if (lease == null) return LeaseResult.Fail(_l["rent.error.leaseNotFound"]);
        if (lease.Status != LeaseStatus.Draft) return LeaseResult.Fail(_l["rent.error.leaseNotDraft"]);

        var property = await _db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == lease.PropertyId, ct);
        if (property == null) return LeaseResult.Fail(_l["rent.error.propertyNotFound"]);
        var conflict = await PropertyConflictAsync(property, lease.Id, ct);
        if (conflict != null) return LeaseResult.Fail(conflict);
        if (lease.EndDate.HasValue && lease.EndDate.Value.Date < BusinessTime.Today)
            return LeaseResult.Fail(_l["rent.error.endBeforeStart"]);

        lease.Status = LeaseStatus.Active;
        lease.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _booking.RecomputePropertyStatusAsync(lease.PropertyId, ct);
        await _audit.LogAsync("Activate", nameof(Lease), lease.Id.ToString(), $"Lease #{lease.Id} activated.");
        return new LeaseResult(true, lease, null);
    }

    public async Task<LeaseResult> EndAsync(int leaseId, string adminUserId, bool terminated, CancellationToken ct = default)
    {
        var lease = await _db.Leases.FirstOrDefaultAsync(l => l.Id == leaseId, ct);
        if (lease == null) return LeaseResult.Fail(_l["rent.error.leaseNotFound"]);
        if (lease.Status is LeaseStatus.Ended or LeaseStatus.Terminated) return LeaseResult.Fail(_l["rent.error.leaseAlreadyEnded"]);

        var today = BusinessTime.Today;
        var wasActive = lease.Status == LeaseStatus.Active;
        lease.Status = terminated ? LeaseStatus.Terminated : LeaseStatus.Ended;
        if (terminated) lease.TerminatedAt = DateTime.UtcNow;
        if (terminated || lease.EndDate == null || lease.EndDate.Value.Date > today) lease.EndDate = today;
        lease.UpdatedAt = DateTime.UtcNow;

        // Invoices for periods that have not started and have no payments are no longer billable.
        var future = await _db.RentInvoices
            .Where(i => i.LeaseId == lease.Id && i.PeriodStart > today && i.PaidAmount == 0
                        && (i.Status == RentInvoiceStatus.Unpaid || i.Status == RentInvoiceStatus.Overdue))
            .ToListAsync(ct);
        foreach (var inv in future) { inv.Status = RentInvoiceStatus.Void; inv.UpdatedAt = DateTime.UtcNow; }

        await _db.SaveChangesAsync(ct);
        if (wasActive) await _booking.RecomputePropertyStatusAsync(lease.PropertyId, ct);
        await _audit.LogAsync(terminated ? "Terminate" : "End", nameof(Lease), lease.Id.ToString(),
            $"Lease #{lease.Id} {(terminated ? "terminated" : "ended")}.");
        return new LeaseResult(true, lease, null);
    }

    // ------------------------------------------------------------------ queries

    public Task<Lease?> GetAsync(int id, CancellationToken ct = default) =>
        _db.Leases.Include(l => l.Property).IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);

    public Task<Lease?> GetForTenantAsync(int id, string tenantUserId, CancellationToken ct = default) =>
        _db.Leases.Include(l => l.Property).IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == id && l.TenantUserId == tenantUserId && l.Status != LeaseStatus.Draft, ct);

    public async Task<IReadOnlyList<Lease>> ListForTenantAsync(string tenantUserId, CancellationToken ct = default) =>
        await _db.Leases.Include(l => l.Property).IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.TenantUserId == tenantUserId && l.Status != LeaseStatus.Draft)
            .OrderByDescending(l => l.StartDate).ToListAsync(ct);

    public async Task<PagedList<Lease>> SearchAsync(LeaseSearch search, CancellationToken ct = default)
    {
        var page = Math.Max(1, search.Page);
        var size = Math.Clamp(search.PageSize, 1, 100);
        var q = _db.Leases.Include(l => l.Property).IgnoreQueryFilters().AsNoTracking().AsQueryable();
        if (search.Status.HasValue) q = q.Where(l => l.Status == search.Status);
        if (search.PropertyId.HasValue) q = q.Where(l => l.PropertyId == search.PropertyId);
        if (!string.IsNullOrEmpty(search.TenantUserId)) q = q.Where(l => l.TenantUserId == search.TenantUserId);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(l => l.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedList<Lease>(items, page, size, total);
    }
}
