using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Dashboards;

/// <summary>Read-only aggregate queries for the dashboard home pages and the sidebar badges (M2).</summary>
public sealed class DashboardStatsService : IDashboardStatsService
{
    private const string BadgeCacheKey = "dash:menu-badges";
    private readonly ApplicationDbContext _db;
    private readonly IMemoryCache _cache;

    public DashboardStatsService(ApplicationDbContext db, IMemoryCache cache)
    {
        _db = db;
        _cache = cache;
    }

    public async Task<AdminCommerceStats> GetAdminCommerceAsync(int days = 14, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 90);
        var today = DateTime.UtcNow.Date;
        var from = today.AddDays(-(days - 1));
        var since30 = today.AddDays(-30);

        var stats = new AdminCommerceStats
        {
            PendingBookings = await _db.Bookings.CountAsync(b => !b.IsDeleted && b.Status == BookingStatus.Pending, ct),
            ActiveBookings = await _db.Bookings.CountAsync(b => !b.IsDeleted &&
                (b.Status == BookingStatus.DepositPaid || b.Status == BookingStatus.PartiallyPaid || b.Status == BookingStatus.Paid), ct),
            ActiveLeases = await _db.Leases.CountAsync(l => !l.IsDeleted && l.Status == LeaseStatus.Active, ct),
            OverdueInstallments = await _db.Installments.CountAsync(i => !i.IsDeleted &&
                (i.Status == InstallmentStatus.Overdue ||
                 ((i.Status == InstallmentStatus.Pending || i.Status == InstallmentStatus.PartiallyPaid) && i.DueDate < today)), ct),
            OverdueRentInvoices = await _db.RentInvoices.CountAsync(r => !r.IsDeleted &&
                (r.Status == RentInvoiceStatus.Overdue ||
                 ((r.Status == RentInvoiceStatus.Unpaid || r.Status == RentInvoiceStatus.PartiallyPaid) && r.DueDate < today)), ct),
            PendingBankTransfers = await _db.BankTransferRecords.CountAsync(t => !t.IsDeleted && t.Status == BankTransferStatus.Submitted, ct),
            PaymentsInReview = await _db.Payments.CountAsync(p => !p.IsDeleted && p.Status == PaymentStatus.Review, ct),
            NewServiceRequests = await _db.ServiceRequests.CountAsync(s => !s.IsDeleted && s.Status == ServiceRequestStatus.New, ct),
            OpenServiceRequests = await _db.ServiceRequests.CountAsync(s => !s.IsDeleted &&
                s.Status != ServiceRequestStatus.Completed && s.Status != ServiceRequestStatus.Cancelled && s.Status != ServiceRequestStatus.Rejected, ct)
        };

        var paidRows = await _db.Payments
            .Where(p => !p.IsDeleted && p.Status == PaymentStatus.Paid && p.PaidAt != null && p.PaidAt >= since30)
            .Select(p => new { p.PaidAt, p.Amount })
            .ToListAsync(ct);
        stats.PaidLast30Days = paidRows.Sum(p => p.Amount);

        var pendingRows = await _db.Payments
            .Where(p => !p.IsDeleted && p.Status == PaymentStatus.Pending)
            .Select(p => p.Amount)
            .ToListAsync(ct);
        stats.PendingPaymentsTotal = pendingRows.Sum();

        var byDay = paidRows
            .Where(p => p.PaidAt!.Value >= from)
            .GroupBy(p => p.PaidAt!.Value.Date)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        for (var d = from; d <= today; d = d.AddDays(1))
            stats.Revenue.Add(new DashboardRevenueDay(d, byDay.TryGetValue(d, out var amt) ? amt : 0m));

        return stats;
    }

    public async Task<CustomerCommerceStats> GetCustomerCommerceAsync(string userId, CancellationToken ct = default)
    {
        var stats = new CustomerCommerceStats();
        if (string.IsNullOrWhiteSpace(userId)) return stats;
        var today = DateTime.UtcNow.Date;

        stats.ActiveBookings = await _db.Bookings.CountAsync(b => !b.IsDeleted && b.UserId == userId &&
            b.Status != BookingStatus.Cancelled && b.Status != BookingStatus.Expired && b.Status != BookingStatus.Completed, ct);

        var openInstallments = await _db.Installments
            .Where(i => !i.IsDeleted && i.Plan!.Booking!.UserId == userId &&
                        i.Plan.Status == InstallmentPlanStatus.Active &&
                        i.Status != InstallmentStatus.Paid && i.Status != InstallmentStatus.Cancelled)
            .Select(i => new { i.DueDate, i.Amount, i.LateFee, i.PaidAmount, i.Status })
            .ToListAsync(ct);
        stats.OutstandingInstallments = openInstallments.Count;
        stats.OverdueInstallments = openInstallments.Count(i => i.Status == InstallmentStatus.Overdue || i.DueDate < today);
        var nextInstallment = openInstallments.OrderBy(i => i.DueDate).FirstOrDefault();
        if (nextInstallment != null)
        {
            stats.NextInstallmentDue = nextInstallment.DueDate;
            stats.NextInstallmentAmount = Math.Max(0, nextInstallment.Amount + nextInstallment.LateFee - nextInstallment.PaidAmount);
        }

        var openRent = await _db.RentInvoices
            .Where(r => !r.IsDeleted && r.Lease!.TenantUserId == userId &&
                        r.Status != RentInvoiceStatus.Paid && r.Status != RentInvoiceStatus.Void)
            .Select(r => new { r.DueDate, r.Amount, r.LateFee, r.PaidAmount })
            .ToListAsync(ct);
        stats.UnpaidRentInvoices = openRent.Count;
        stats.RentOutstanding = openRent.Sum(r => Math.Max(0, r.Amount + r.LateFee - r.PaidAmount));
        stats.NextRentDue = openRent.Count == 0 ? null : openRent.Min(r => r.DueDate);

        stats.OpenServiceRequests = await _db.ServiceRequests.CountAsync(s => !s.IsDeleted && s.UserId == userId &&
            s.Status != ServiceRequestStatus.Completed && s.Status != ServiceRequestStatus.Cancelled && s.Status != ServiceRequestStatus.Rejected, ct);
        stats.AwaitingPaymentServiceRequests = await _db.ServiceRequests.CountAsync(s => !s.IsDeleted && s.UserId == userId && !s.IsPaid &&
            (s.Status == ServiceRequestStatus.Quoted || s.Status == ServiceRequestStatus.Confirmed), ct);
        stats.AssignedJobs = await _db.ServiceRequests.CountAsync(s => !s.IsDeleted && s.AssignedProviderUserId == userId &&
            (s.Status == ServiceRequestStatus.Assigned || s.Status == ServiceRequestStatus.InProgress), ct);
        stats.PaidPayments = await _db.Payments.CountAsync(p => !p.IsDeleted && p.UserId == userId && p.Status == PaymentStatus.Paid, ct);
        return stats;
    }

    public async Task<IReadOnlyDictionary<string, int>> GetMenuBadgesAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(BadgeCacheKey, out IReadOnlyDictionary<string, int>? cached) && cached != null)
            return cached;

        var today = DateTime.UtcNow.Date;
        var badges = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["property-requests"] = await _db.Properties.CountAsync(p => !p.IsActive && !p.IsDeleted, ct),
            ["agent-requests"] = await _db.AgentApplications.CountAsync(a => a.Status == AgentApplicationStatus.Pending, ct),
            ["contacts"] = await _db.Contacts.CountAsync(c => !c.IsDeleted && !c.IsRead, ct),
            ["bookings"] = await _db.Bookings.CountAsync(b => !b.IsDeleted && b.Status == BookingStatus.Pending, ct),
            ["bank-transfers"] = await _db.BankTransferRecords.CountAsync(t => !t.IsDeleted && t.Status == BankTransferStatus.Submitted, ct),
            ["payments"] = await _db.Payments.CountAsync(p => !p.IsDeleted && p.Status == PaymentStatus.Review, ct),
            ["service-requests"] = await _db.ServiceRequests.CountAsync(s => !s.IsDeleted && s.Status == ServiceRequestStatus.New, ct),
            ["installments"] = await _db.Installments.CountAsync(i => !i.IsDeleted &&
                (i.Status == InstallmentStatus.Overdue ||
                 ((i.Status == InstallmentStatus.Pending || i.Status == InstallmentStatus.PartiallyPaid) && i.DueDate < today)), ct),
            ["rent-invoices"] = await _db.RentInvoices.CountAsync(r => !r.IsDeleted &&
                (r.Status == RentInvoiceStatus.Overdue ||
                 ((r.Status == RentInvoiceStatus.Unpaid || r.Status == RentInvoiceStatus.PartiallyPaid) && r.DueDate < today)), ct)
        };
        IReadOnlyDictionary<string, int> result = badges;
        _cache.Set(BadgeCacheKey, result, TimeSpan.FromSeconds(45));
        return result;
    }
}
